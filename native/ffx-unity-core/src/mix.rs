// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B421, mix-tracker): Rikku's Mix recipe table (battle/kernel/prepare.bin),
// live Mix execution observer (MsCheckRikkuLimit + MsCommandCueProcess), and fast
// change-hashed item inventory snapshot.

//! Observes Rikku's Mix at execution time and exposes the game's pair -> result table
//! (`prepare.bin`) plus the live item inventory (`g_SaveItemIds` / `g_SaveItemCounts`).
//!
//! # How a Mix is observed
//!
//! 1. `MsParseCommand` calls `MsCheckRikkuLimit(i, actor, cue)` (`0x007a_fbd0`) through
//!    `ffx_host::table` when a command cue begins with `0x311e` (Mix). When it returns `1`,
//!    the cue still holds the two chosen item IDs (scanned identically to `MsSetRikkuLimit`,
//!    skipping `0xff`, `0x311e`, `0x3001`), and `actor + 0x717` is `0`. We stash a `PendingMix`.
//! 2. Once `g_MixTable` finishes loading, `MsCommandCueProcess` (`0x0079_2210`) invokes
//!    `MsParseCommand` -> `MsSetRikkuLimit` (`0x007b_0520`), which consumes the two items,
//!    looks up the mixed command in `g_MixTable` (`0x0173_0870`), writes the result command ID
//!    into `cue + 8`, and sets `actor + 0x717 = 1`.
//! 3. Immediately after `MsCommandCueProcess` returns, if `pending` sees `actor + 0x717 != 0`,
//!    we read `result = u16(cue + 8)`, refresh our cached Mix table from live `g_MixTable`
//!    (so any file mod overriding `prepare.bin` takes effect), clear `pending`, and append one
//!    `MixEvent` to the ring buffer (bumping the atomic sequence counter).
//!
//! No game text is ever stored here; names are resolved at run time from the player's language.

use std::collections::VecDeque;
use std::path::Path;
use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::sync::{Mutex, OnceLock, PoisonError};

use ffx_battle::state::bridge::STATUS as BATTLE_STATUS;
use ffx_bridge::Mem as _;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `MsCheckRikkuLimit(i, actor, cue)` (`0x007a_fbd0`), called via `ffx_host::table` from `MsParseCommand`.
const MS_CHECK_RIKKU_LIMIT: u32 = 0x007a_fbd0;
/// `MsCommandCueProcess()` (`0x0079_2210`), called each battle frame via `ffx_host::table`.
const MS_COMMAND_CUE_PROCESS: u32 = 0x0079_2210;
/// `g_MixTable` (`0x0173_0870`): Rikku's mix Excel table loaded into guest RAM by `MsCheckRikkuLimit`.
const G_MIX_TABLE: u32 = 0x0173_0870;
/// `g_SaveItemIds` (`112 * u16`) and `g_SaveItemCounts` (`112 * u8`).
const G_SAVE_ITEM_IDS: u32 = 0x0113_095c;
const G_SAVE_ITEM_COUNTS: u32 = 0x0113_0b5c;
const ITEM_SLOTS: usize = 0x70;
/// Actor offset `+0x717`: set to 1 by `MsSetRikkuLimit` once the two items are spent and `cue + 8` holds the result.
const ACTOR_MIX_DONE_OFF: u32 = 0x717;
/// Actor offset `+0xdf0`: command execution stage (`3` or `4` when `MsCommandCueProcess` succeeded; `2` or `0` on failure).
const ACTOR_STAGE_OFF: u32 = 0xdf0;
/// Maximum command slots in one `0x48`-byte FFX battle command cue entry (`8 + 4 * 16 = 0x48`).
const MAX_CUE_SLOTS: u32 = 4;
/// Maximum number of Mix events retained in the ring buffer.
const EVENT_CAP: usize = 32;
/// Maximum item count accepted from `prepare.bin` (FFX has 112 items, `0x00..0x6f`).
const MAX_TABLE_ITEMS: usize = 256;

/// Archive paths for category `0xd` file `0x20` (`prepare.bin`), in load priority order.
const PREPARE_PATHS: [&str; 2] = [
    "ffx_ps2/ffx/master/jppc/battle/kernel/prepare.bin",
    "ffx_ps2/ffx/master/inpc/battle/kernel/prepare.bin",
];

/// Encoded "FXMX" v1 table cache.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct MixTable {
    pub(crate) item_count: u16,
    /// Lower-triangle entries: index `(lo, hi)` (with `lo <= hi < item_count`) is at `hi * (hi + 1) / 2 + lo`.
    pub(crate) results: Vec<u16>,
    /// True once refreshed from live guest RAM (`g_MixTable`), so modded `prepare.bin` wins.
    pub(crate) from_live: bool,
}

impl MixTable {
    /// Parses `prepare.bin` bytes (`ffx_kernel::Table` Excel container).
    /// Record `hi` holds at byte offset `lo * 2` the little-endian `u16` result command ID for `(lo, hi)`.
    pub(crate) fn from_excel_bytes(bytes: &[u8]) -> Option<Self> {
        let table = ffx_kernel::Table::parse(bytes).ok()?;
        let max_id = table.ids().max()?;
        let count = usize::from(max_id) + 1;
        if count == 0 || count > MAX_TABLE_ITEMS {
            return None;
        }
        let tri_len = count * (count + 1) / 2;
        let mut results = vec![0u16; tri_len];
        let mut any = false;
        for hi in 0..count {
            let Some(rec) = table.record(hi as u16) else {
                continue;
            };
            let base = hi * (hi + 1) / 2;
            for lo in 0..=hi {
                let off = lo * 2;
                if off + 2 <= rec.len() {
                    let cmd = u16::from_le_bytes([rec[off], rec[off + 1]]);
                    results[base + lo] = cmd;
                    if cmd != 0 {
                        any = true;
                    }
                }
            }
        }
        if !any {
            return None;
        }
        #[allow(clippy::cast_possible_truncation)] // bounded by MAX_TABLE_ITEMS <= 256
        Some(Self {
            item_count: count as u16,
            results,
            from_live: false,
        })
    }

    /// Reads `g_MixTable` directly from guest RAM (`MsGetExcelData` header + segments).
    pub(crate) fn from_guest_ram(arena: &Arena, base: u32) -> Option<Self> {
        if base == 0 || !arena.is_mapped(base, 20) {
            return None;
        }
        let mut hdr = [0u8; 8];
        arena.read_bytes(base, &mut hdr);
        let seg_count = i16::from_le_bytes([hdr[0], hdr[1]]);
        if !(1..=16).contains(&seg_count) {
            return None;
        }
        let seg_bytes = usize::try_from(seg_count).ok()? * 12;
        if !arena.is_mapped(base.wrapping_add(8), seg_bytes) {
            return None;
        }
        let mut segs = vec![0u8; seg_bytes];
        arena.read_bytes(base.wrapping_add(8), &mut segs);

        let mut max_id = 0usize;
        let mut parsed_segs = Vec::with_capacity(seg_count as usize);
        for s in 0..(seg_count as usize) {
            let o = s * 12;
            let first = u16::from_le_bytes([segs[o], segs[o + 1]]);
            let last = u16::from_le_bytes([segs[o + 2], segs[o + 3]]);
            let stride = u16::from_le_bytes([segs[o + 4], segs[o + 5]]);
            let data_off = u32::from_le_bytes([segs[o + 8], segs[o + 9], segs[o + 10], segs[o + 11]]);
            if last < first || stride < 2 || usize::from(last) >= MAX_TABLE_ITEMS {
                return None;
            }
            max_id = max_id.max(usize::from(last));
            parsed_segs.push((first, last, stride, data_off));
        }
        let count = max_id + 1;
        let tri_len = count * (count + 1) / 2;
        let mut results = vec![0u16; tri_len];
        let mut any = false;
        let mut row_buf = Vec::new();
        for (first, last, stride, data_off) in parsed_segs {
            let rec_count = usize::from(last - first) + 1;
            let (start, span) = segment_span_range(base, data_off, rec_count, stride)?;
            if !arena.is_mapped(start, span) {
                return None;
            }
            row_buf.resize(usize::from(stride), 0);
            for hi in usize::from(first)..=usize::from(last) {
                let rec_addr = start.wrapping_add(((hi - usize::from(first)) * usize::from(stride)) as u32);
                arena.read_bytes(rec_addr, &mut row_buf);
                let tri_base = hi * (hi + 1) / 2;
                for lo in 0..=hi {
                    let off = lo * 2;
                    if off + 2 <= row_buf.len() {
                        let cmd = u16::from_le_bytes([row_buf[off], row_buf[off + 1]]);
                        results[tri_base + lo] = cmd;
                        if cmd != 0 {
                            any = true;
                        }
                    }
                }
            }
        }
        if !any {
            return None;
        }
        #[allow(clippy::cast_possible_truncation)]
        Some(Self {
            item_count: count as u16,
            results,
            from_live: true,
        })
    }

    /// Looks up the result command ID for item indices `(a, b)` (0-based or `0x2000 | idx`).
    #[cfg(test)]
    pub(crate) fn lookup(&self, item_a: u16, item_b: u16) -> Option<u16> {
        let x = usize::from(item_a & 0x0fff);
        let y = usize::from(item_b & 0x0fff);
        let (lo, hi) = if x > y { (y, x) } else { (x, y) };
        if hi >= usize::from(self.item_count) {
            return None;
        }
        let cmd = self.results[hi * (hi + 1) / 2 + lo];
        (cmd != 0).then_some(cmd)
    }

    /// Encodes the table into the `"FXMX"` v1 binary format.
    pub(crate) fn encode(&self, out: &mut Vec<u8>) {
        out.clear();
        out.reserve(8 + self.results.len() * 2);
        out.extend_from_slice(b"FXMX");
        out.extend_from_slice(&1u16.to_le_bytes());
        out.extend_from_slice(&self.item_count.to_le_bytes());
        for &cmd in &self.results {
            out.extend_from_slice(&cmd.to_le_bytes());
        }
    }
}

/// One executed Rikku Mix event recorded at the moment `MsSetRikkuLimit` commits.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct MixEvent {
    pub(crate) seq: u32,
    pub(crate) update: u32,
    pub(crate) item_a: u16,
    pub(crate) item_b: u16,
    pub(crate) result: u16,
    pub(crate) actor: u8,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum PendingOutcome {
    Wait,
    Clear,
    Emit(u16),
}

/// Evaluates the post-`MsCommandCueProcess` state for a stashed `PendingMix`.
#[allow(clippy::too_many_arguments)]
pub(crate) fn evaluate_pending_mix(
    pending_chr: u8,
    cue_actor: u8,
    cue_state: u8,
    mix_done: u8,
    actor_stage: u8,
    ret_eax: u32,
    targets: u32,
    result: u16,
) -> PendingOutcome {
    if cue_actor != pending_chr {
        return PendingOutcome::Clear;
    }
    if mix_done != 0 {
        if ret_eax != 0
            && targets != 0
            && matches!(actor_stage, 3 | 4)
            && result != 0
            && result != 0xff
            && result != 0x311e
        {
            PendingOutcome::Emit(result)
        } else {
            PendingOutcome::Clear
        }
    } else if matches!(cue_state, 4 | 5) {
        PendingOutcome::Wait
    } else {
        PendingOutcome::Clear
    }
}

/// Computes `(start_addr, byte_span)` for a `g_MixTable` segment in guest RAM, rejecting 32-bit wraparound.
pub(crate) fn segment_span_range(base: u32, data_off: u32, rec_count: usize, stride: u16) -> Option<(u32, usize)> {
    let span = rec_count.checked_mul(usize::from(stride))?;
    let span_u32 = u32::try_from(span).ok()?;
    let start = base.checked_add(data_off)?;
    start.checked_add(span_u32)?;
    Some((start, span))
}

#[derive(Clone, Copy, Debug)]
struct PendingMix {
    chr: u8,
    actor: u32,
    cue: u32,
    item_a: u16,
    item_b: u16,
}

#[derive(Default)]
struct State {
    table: Option<MixTable>,
    pending: Option<PendingMix>,
    events: VecDeque<MixEvent>,
    next_seq: u32,
}

static STATE: OnceLock<Mutex<State>> = OnceLock::new();
static HAS_PENDING: AtomicBool = AtomicBool::new(false);
static LATEST_SEQ: AtomicU32 = AtomicU32::new(0);

fn lock() -> std::sync::MutexGuard<'static, State> {
    STATE
        .get_or_init(|| Mutex::new(State::default()))
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

/// True when `--selftest-mix-tracker` is active (allows `SelfCheckFullGauge` during the live Mix self-test).
#[must_use]
pub fn self_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref()
            .to_str()
            .is_some_and(|s| s == "--selftest-mix-tracker" || s.starts_with("--selftest-mix-tracker="))
    })
}

/// Resets transient pending/event state and cached table at boot (reloaded by `load_table_from_game`).
pub(crate) fn reset() {
    HAS_PENDING.store(false, Ordering::Release);
    LATEST_SEQ.store(0, Ordering::Release);
    let mut s = lock();
    s.table = None;
    s.pending = None;
    s.events.clear();
    s.next_seq = 0;
}

/// Registers the Mix observer hooks on `table` before boot.
pub(crate) fn register(table: &mut Table) {
    assert!(
        table.chain(MS_CHECK_RIKKU_LIMIT, Link::Rust(on_check_rikku_limit)),
        "no port at MsCheckRikkuLimit"
    );
    assert!(
        table.chain(MS_COMMAND_CUE_PROCESS, Link::Rust(on_command_cue_process)),
        "no port at MsCommandCueProcess"
    );
}

/// Loads `battle/kernel/prepare.bin` read-only from `game_dir/data/FFX_Data.vbf` at boot.
pub(crate) fn load_table_from_game(game_dir: &Path) -> bool {
    let vbf_path = game_dir.join("data").join("FFX_Data.vbf");
    let Ok(archive) = ffx_vbf::Archive::open(&vbf_path) else {
        return false;
    };
    for path in PREPARE_PATHS {
        let Some(entry) = archive.find(path) else {
            continue;
        };
        let Ok(bytes) = archive.read(entry) else {
            continue;
        };
        if let Some(tbl) = MixTable::from_excel_bytes(&bytes) {
            lock().table = Some(tbl);
            return true;
        }
    }
    false
}

/// Extracts the first two item IDs from a Mix cue entry, using the exact scan of `MsSetRikkuLimit`.
pub(crate) fn extract_cue_items<F>(count: u8, mut read_u16: F) -> Option<(u16, u16)>
where
    F: FnMut(u32) -> u16,
{
    let mut items = [0xffu16; 2];
    let mut n = 0usize;
    for k in 0..u32::from(count).min(MAX_CUE_SLOTS) {
        for o in [8u32, 10u32] {
            let id = read_u16(k * 16 + o);
            if !matches!(id, 0xff | 0x311e | 0x3001) && n < 2 {
                items[n] = id;
                n += 1;
            }
        }
    }
    (n >= 2).then_some((items[0], items[1]))
}

fn on_check_rikku_limit(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !e.is_main() || ret.eax == 0 {
        return ret;
    }
    let chr = args.arg(Conv::Cdecl, 0);
    let actor = args.arg(Conv::Cdecl, 1);
    let cue = args.arg(Conv::Cdecl, 2);
    let arena = e.arena();
    let Some(done_addr) = actor.checked_add(ACTOR_MIX_DONE_OFF) else {
        return ret;
    };
    if actor == 0 || cue == 0 || !arena.is_mapped(cue, 0x48) || !arena.is_mapped(done_addr, 1) {
        return ret;
    }
    let mem = e.mem();
    if mem.read::<u8>(done_addr) != 0 {
        return ret;
    }
    let count = mem.read::<u8>(cue.wrapping_add(3));
    if let Some((item_a, item_b)) = extract_cue_items(count, |off| {
        let Some(addr) = cue.checked_add(off) else {
            return 0xff;
        };
        if arena.is_mapped(addr, 2) {
            mem.read::<u16>(addr)
        } else {
            0xff
        }
    }) {
        let mut s = lock();
        #[allow(clippy::cast_possible_truncation)]
        {
            s.pending = Some(PendingMix {
                chr: chr as u8,
                actor,
                cue,
                item_a,
                item_b,
            });
        }
        HAS_PENDING.store(true, Ordering::Release);
    }
    ret
}

fn on_command_cue_process(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !HAS_PENDING.load(Ordering::Acquire) || !e.is_main() {
        return ret;
    }
    let pending = match lock().pending {
        Some(p) => p,
        None => {
            HAS_PENDING.store(false, Ordering::Release);
            return ret;
        }
    };
    let arena = e.arena();
    let mem = e.mem();
    let battle_status_addr = mem.rebase(BATTLE_STATUS.sym);
    let in_battle = arena.is_mapped(battle_status_addr, 4) && BATTLE_STATUS.get(&mem) != 0;
    let done_addr = pending.actor.checked_add(ACTOR_MIX_DONE_OFF);
    let stage_addr = pending.actor.checked_add(ACTOR_STAGE_OFF);
    if !in_battle
        || done_addr.is_none_or(|a| !arena.is_mapped(a, 1))
        || stage_addr.is_none_or(|a| !arena.is_mapped(a, 1))
        || !arena.is_mapped(pending.cue, 0x14)
    {
        let mut s = lock();
        s.pending = None;
        HAS_PENDING.store(false, Ordering::Release);
        return ret;
    }
    let cue_actor = mem.read::<u8>(pending.cue);
    let cue_state = mem.read::<u8>(pending.cue.wrapping_add(4));
    let mix_done = mem.read::<u8>(done_addr.unwrap());
    let actor_stage = mem.read::<u8>(stage_addr.unwrap());
    let targets = mem.read::<u32>(pending.cue.wrapping_add(0x10));
    let result = mem.read::<u16>(pending.cue.wrapping_add(8));
    match evaluate_pending_mix(
        pending.chr,
        cue_actor,
        cue_state,
        mix_done,
        actor_stage,
        ret.eax,
        targets,
        result,
    ) {
        PendingOutcome::Wait => {}
        PendingOutcome::Clear => {
            let mut s = lock();
            s.pending = None;
            HAS_PENDING.store(false, Ordering::Release);
        }
        PendingOutcome::Emit(result) => {
            let update = e.shared().clock.frame();
            // Refresh cached Mix table from live g_MixTable once so modded prepare.bin is reflected.
            let live_table = {
                let need_live = lock().table.as_ref().is_none_or(|t| !t.from_live);
                if need_live {
                    MixTable::from_guest_ram(arena, mem.rebase(G_MIX_TABLE))
                } else {
                    None
                }
            };
            let mut s = lock();
            if let Some(tbl) = live_table {
                s.table = Some(tbl);
            }
            s.pending = None;
            HAS_PENDING.store(false, Ordering::Release);
            s.next_seq = s.next_seq.wrapping_add(1).max(1);
            let seq = s.next_seq;
            if s.events.len() >= EVENT_CAP {
                s.events.pop_front();
            }
            s.events.push_back(MixEvent {
                seq,
                update,
                item_a: pending.item_a,
                item_b: pending.item_b,
                result,
                actor: pending.chr,
            });
            LATEST_SEQ.store(seq, Ordering::Release);
        }
    }
    ret
}

/// Latest recorded Mix event sequence number (0 before any Mix).
pub(crate) fn latest_event_seq() -> u32 {
    LATEST_SEQ.load(Ordering::Acquire)
}

/// Encodes the cached Mix table into `out`; returns `true` if a table is loaded.
pub(crate) fn encode_table(out: &mut Vec<u8>) -> bool {
    let s = lock();
    let Some(tbl) = s.table.as_ref() else {
        out.clear();
        return false;
    };
    tbl.encode(out);
    true
}

/// Encodes all recorded Mix events with `seq > since_seq` into `out` (16 bytes each).
/// Returns the number of events written.
pub(crate) fn encode_events(since_seq: u32, out: &mut Vec<u8>) -> i32 {
    out.clear();
    if LATEST_SEQ.load(Ordering::Acquire) <= since_seq {
        return 0;
    }
    let s = lock();
    let mut count = 0i32;
    for ev in &s.events {
        if ev.seq <= since_seq {
            continue;
        }
        out.extend_from_slice(&ev.seq.to_le_bytes());
        out.extend_from_slice(&ev.update.to_le_bytes());
        out.extend_from_slice(&ev.item_a.to_le_bytes());
        out.extend_from_slice(&ev.item_b.to_le_bytes());
        out.extend_from_slice(&ev.result.to_le_bytes());
        out.push(ev.actor);
        out.push(0);
        count += 1;
    }
    count
}

/// Reads the 112-slot party item inventory from guest RAM and encodes it only when its FNV-1a hash differs from `last_hash`.
/// Returns `Ok(Some(hash))` when changed and `out` was populated, `Ok(None)` when unchanged, `Err(())` when unmapped.
pub(crate) fn encode_inventory_if_changed(
    arena: &Arena,
    last_hash: u64,
    out: &mut Vec<u8>,
) -> Result<Option<u64>, ()> {
    if !arena.is_mapped(G_SAVE_ITEM_IDS, ITEM_SLOTS * 2) || !arena.is_mapped(G_SAVE_ITEM_COUNTS, ITEM_SLOTS) {
        return Err(());
    }
    let mut id_bytes = [0u8; ITEM_SLOTS * 2];
    let mut cnt_bytes = [0u8; ITEM_SLOTS];
    arena.read_bytes(G_SAVE_ITEM_IDS, &mut id_bytes);
    arena.read_bytes(G_SAVE_ITEM_COUNTS, &mut cnt_bytes);

    let mut hash: u64 = 0xcbf2_9ce4_8422_2325;
    for i in 0..ITEM_SLOTS {
        let id = u16::from_le_bytes([id_bytes[i * 2], id_bytes[i * 2 + 1]]);
        let cnt = cnt_bytes[i];
        // Normalize empty slots so interior holes don't cause spurious hashes when counts are 0.
        let (nid, ncnt) = if id != 0x00ff && (id & 0xf000) == 0x2000 && cnt > 0 {
            (id, cnt)
        } else {
            (0x00ff, 0)
        };
        hash ^= u64::from(nid);
        hash = hash.wrapping_mul(0x0000_0100_0000_01b3);
        hash ^= u64::from(ncnt);
        hash = hash.wrapping_mul(0x0000_0100_0000_01b3);
    }
    if hash == 0 {
        hash = 1;
    }
    if hash == last_hash {
        return Ok(None);
    }
    out.clear();
    for i in 0..ITEM_SLOTS {
        let id = u16::from_le_bytes([id_bytes[i * 2], id_bytes[i * 2 + 1]]);
        let cnt = cnt_bytes[i];
        if id != 0x00ff && (id & 0xf000) == 0x2000 && cnt > 0 {
            out.extend_from_slice(&id.to_le_bytes());
            out.push(cnt);
            #[allow(clippy::cast_possible_truncation)]
            out.push(i as u8);
        }
    }
    Ok(Some(hash))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn synthetic_prepare_bin(rows: &[&[u16]]) -> Vec<u8> {
        let count = rows.len();
        let stride = rows.iter().map(|r| r.len() * 2).max().unwrap_or(2);
        let data_off = 20u32;
        let mut out = Vec::with_capacity(data_off as usize + count * stride);
        // Header: seg_count = 1 (i16), 6 pad bytes
        out.extend_from_slice(&1i16.to_le_bytes());
        out.extend_from_slice(&[0u8; 6]);
        // Segment: first=0, last=count-1, stride, data_len=count*stride, data_off=20
        out.extend_from_slice(&0u16.to_le_bytes());
        out.extend_from_slice(&((count - 1) as u16).to_le_bytes());
        out.extend_from_slice(&(stride as u16).to_le_bytes());
        out.extend_from_slice(&((count * stride) as u16).to_le_bytes());
        out.extend_from_slice(&data_off.to_le_bytes());
        for row in rows {
            let mut rec = vec![0u8; stride];
            for (i, &v) in row.iter().enumerate() {
                rec[i * 2..i * 2 + 2].copy_from_slice(&v.to_le_bytes());
            }
            out.extend_from_slice(&rec);
        }
        out
    }

    #[test]
    fn parse_and_encode_synthetic_prepare_bin() {
        let bytes = synthetic_prepare_bin(&[
            &[0x3084],
            &[0x3085, 0x3086],
            &[0x3087, 0x3088, 0x3089],
        ]);
        let tbl = MixTable::from_excel_bytes(&bytes).expect("valid table");
        assert_eq!(tbl.item_count, 3);
        // Symmetric lookup
        assert_eq!(tbl.lookup(0x2000, 0x2000), Some(0x3084));
        assert_eq!(tbl.lookup(0x2000, 0x2001), Some(0x3085));
        assert_eq!(tbl.lookup(0x2001, 0x2000), Some(0x3085));
        assert_eq!(tbl.lookup(0x2002, 0x2001), Some(0x3088));
        assert_eq!(tbl.lookup(0x2002, 0x2002), Some(0x3089));
        assert_eq!(tbl.lookup(0x2003, 0x2000), None);

        let mut enc = Vec::new();
        tbl.encode(&mut enc);
        assert_eq!(&enc[0..4], b"FXMX");
        assert_eq!(u16::from_le_bytes([enc[4], enc[5]]), 1);
        assert_eq!(u16::from_le_bytes([enc[6], enc[7]]), 3);
        assert_eq!(enc.len(), 8 + 6 * 2);
    }

    #[test]
    fn extract_cue_items_skips_mix_sentinel_and_uses_first_two() {
        // Cue entry 0: +8 = 0x311e (Mix), +10 = 0x2000 (item 0)
        // Cue entry 1: +24 = 0x2001 (item 1), +26 = 0xff
        let words: [(u32, u16); 4] = [(8, 0x311e), (10, 0x2000), (24, 0x2001), (26, 0x00ff)];
        let got = extract_cue_items(2, |off| {
            words.iter().find(|(o, _)| *o == off).map_or(0xff, |(_, v)| *v)
        });
        assert_eq!(got, Some((0x2000, 0x2001)));

        // Single item only -> None
        let one = extract_cue_items(1, |off| if off == 8 { 0x311e } else if off == 10 { 0x2000 } else { 0xff });
        assert_eq!(one, None);
    }

    #[test]
    fn extract_cue_items_stops_at_four_slot_cue_boundary() {
        // Items placed only at slot 4 (offset 4*16+8 = 72, past the 0x48-byte cue entry) must not be read.
        let got = extract_cue_items(8, |off| match off {
            72 => 0x2000,
            74 => 0x2001,
            _ => 0xff,
        });
        assert_eq!(got, None);
    }

    #[test]
    fn evaluate_pending_mix_rejects_failed_and_shifted_cues() {
        // Happy path: Rikku's cue succeeded (targets != 0, started = 1, stage = 3 or 4).
        assert_eq!(
            evaluate_pending_mix(6, 6, 1, 1, 3, 1, 0x100, 0x3090),
            PendingOutcome::Emit(0x3090)
        );
        assert_eq!(
            evaluate_pending_mix(6, 6, 2, 1, 4, 1, 0x100, 0x30bc),
            PendingOutcome::Emit(0x30bc)
        );
        // Waiting in state 4 or 5 while async prepare.bin load finishes.
        assert_eq!(evaluate_pending_mix(6, 6, 4, 0, 0, 0, 0, 0x311e), PendingOutcome::Wait);
        assert_eq!(evaluate_pending_mix(6, 6, 5, 0, 0, 0, 0, 0x311e), PendingOutcome::Wait);
        // Failed Mix: targets == 0 (ms_set_rikku_limit sets +0x717=1 but returns 1, started=0).
        assert_eq!(evaluate_pending_mix(6, 6, 5, 1, 0, 0, 0, 0x30b4), PendingOutcome::Clear);
        // Failed Mix: targets != 0 in ms_set_rikku_limit, then !done in MsCommandCueProcess (stage stays 2).
        assert_eq!(evaluate_pending_mix(6, 6, 1, 1, 2, 1, 0x100, 0x30b4), PendingOutcome::Clear);
        // Shifted cue: Rikku's cue deleted, another actor's cue (chr=1, state=1) shifted into slot 0.
        assert_eq!(evaluate_pending_mix(6, 1, 1, 0, 0, 0, 0, 0x3000), PendingOutcome::Clear);
        assert_eq!(evaluate_pending_mix(6, 1, 1, 1, 3, 1, 0x100, 0x3090), PendingOutcome::Clear);
        // Cancelled/replaced cue for same actor: no longer in state 4 or 5 while mix_done == 0.
        assert_eq!(evaluate_pending_mix(6, 6, 1, 0, 0, 0, 0, 0x3000), PendingOutcome::Clear);
    }

    #[test]
    fn segment_span_range_rejects_32bit_wraparound() {
        assert!(segment_span_range(0x0173_0870, 0xffff_ff00, 4, 8).is_none());
        assert!(segment_span_range(0xffff_fff0, 0x10, 1, 2).is_none());
        assert_eq!(segment_span_range(0x0173_0870, 0x20, 4, 8), Some((0x0173_0890, 32)));
    }

    #[test]
    fn reset_clears_cached_table() {
        let bytes = synthetic_prepare_bin(&[&[0x308b]]);
        let tbl = MixTable::from_excel_bytes(&bytes).expect("valid table");
        lock().table = Some(tbl);
        reset();
        assert!(lock().table.is_none(), "reset() must clear cached table");
    }

    #[test]
    fn game_data_prepare_bin_parses_all_mix_results() {
        let Some(dir) = crate::test_support::game_dir("mix::game_data_prepare_bin_parses_all_mix_results") else {
            return;
        };
        let vbf_path = dir.join("data").join("FFX_Data.vbf");
        let archive = ffx_vbf::Archive::open(&vbf_path).expect("open FFX_Data.vbf");
        let entry = PREPARE_PATHS
            .iter()
            .find_map(|p| archive.find(p))
            .expect("prepare.bin in FFX_Data.vbf");
        let bytes = archive.read(entry).expect("read prepare.bin");
        let tbl = MixTable::from_excel_bytes(&bytes).expect("parse prepare.bin");
        assert!(tbl.item_count >= 100, "expected >=100 items, got {}", tbl.item_count);

        let mut uniq = std::collections::BTreeMap::<u16, usize>::new();
        for &cmd in &tbl.results {
            if cmd != 0 {
                *uniq.entry(cmd).or_default() += 1;
            }
        }
        assert_eq!(uniq.len(), 64, "FFX has 64 distinct Mix Overdrive results, got {}", uniq.len());
        // Verify command.bin has a record for every Mix result ID (numeric check only; no game text printed).
        let cmd_entry = archive
            .find("ffx_ps2/ffx/master/new_uspc/battle/kernel/command.bin")
            .expect("command.bin");
        let cmd_bytes = archive.read(cmd_entry).expect("read command.bin");
        let cmd_table = ffx_kernel::Table::parse(&cmd_bytes).expect("parse command.bin");
        for &cmd_id in uniq.keys() {
            assert!(
                cmd_table.record(cmd_id & 0x0fff).is_some(),
                "missing command.bin record for Mix result 0x{cmd_id:04x}"
            );
        }
    }
}
