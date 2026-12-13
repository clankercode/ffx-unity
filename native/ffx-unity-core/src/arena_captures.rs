// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B289, arena-ui; shared with lane B291, capture-helper).

//! Read-only reader for FFX's Monster Arena capture counts and 139-entry
//! monster list (`0x00c86708`, `NkzGetMonsterListNum() = 139`).
//!
//! Reads capture counts directly from `g_SaveData` the way the game does
//! (`ffx_battle::save::bridge::ms_get_monster_capture`, `CAPTURES` at
//! `0x01130c9c` = `ScriptStorage + 0x4020`) and arena unlock flags via
//! `ms_get_save_event_flag` (`0x0113085c`, bits 0..3) and
//! `SaveFields.ProgressionFlagsMonsterArenaUnlockQuest` (`ScriptStorage + 0x9f`).
//!
//! Runs as a lightweight update-boundary observer: when the 139 capture bytes
//! and unlock flags have not changed since the last update, it takes no lock
//! and allocates nothing. Never writes to guest memory except through the
//! strictly `--selftest-arena`-gated self-check seeder.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::save::bridge::{CAPTURES, ms_get_monster_capture, ms_get_save_event_flag};
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::Overlay;

/// `g_SaveData` valid check (`SaveData` script storage base = `0x0112_cc7c`).
const SCRIPT_STORAGE: u32 = 0x0112_cc7c;
/// `SaveFields.ProgressionFlagsMonsterArenaUnlockQuest` (`ScriptStorage + 0x9f`).
pub const UNLOCK_QUEST_ADDR: u32 = SCRIPT_STORAGE + 0x009f;
/// `0x00c86708`: 139 entries × 8 bytes (`monster_id`, `species_id`, `area_id`, pad).
pub const MONSTER_LIST_ADDR: u32 = 0x00c8_6708;
/// `NkzGetMonsterListNum()` (`0x00a5cb20`): 139 entries (104 capturable + 35 creations).
pub const MONSTER_LIST_LEN: usize = 139;
/// First 104 entries (`0..104`) are area-capturable fiends; `104..139` are Arena Creations.
pub const CAPTURABLE_LEN: usize = 104;
/// Maximum captures per fiend kept by `AddMonsterCapture`.
pub const MAX_CAPTURES: u8 = 10;
/// `area_id` values for the three Arena Creation categories.
pub const AREA_ORIGINAL: u16 = 100;
pub const AREA_SPECIES_CONQUEST: u16 = 101;
pub const AREA_AREA_CONQUEST: u16 = 102;
/// `species_id` value for monsters not belonging to a Species Conquest family.
pub const SPECIES_NONE: u16 = 1000;

/// Wire constants (`native/include/ffx_unity_arena.h`).
pub const MAGIC: [u8; 4] = *b"FXAC";
pub const VERSION: u16 = 1;
pub const HEADER_BYTES: usize = 16;
pub const ENTRY_BYTES: usize = 12;
pub const BYTES: usize = HEADER_BYTES + MONSTER_LIST_LEN * ENTRY_BYTES;

/// Header flags (`ffx_unity_arena.h`).
pub const FLAG_VALID: u16 = 0x01;
pub const FLAG_ARENA_UNLOCKED: u16 = 0x02;
pub const FLAG_AREA_CONQUEST: u16 = 0x04;
pub const FLAG_SPECIES_CONQUEST: u16 = 0x08;
pub const FLAG_ORIGINAL: u16 = 0x10;

/// One entry of the game's 139-entry Monster Arena list (`0x00c86708`) paired
/// with its live capture count (`MsGetMonsterCapture(index)`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct ArenaMonsterEntry {
    /// Capture slot index `0..139` (argument to `MsGetMonsterCapture`).
    pub index: u16,
    /// Battle / kernel monster ID (`1..=318`, `mNNN`).
    pub monster_id: u16,
    /// Species Conquest family ID (`1001..=1015`, or `1000` for none).
    pub species_id: u16,
    /// Area ID (`2..=14` for Spira areas; `100` Original, `101` Species, `102` Area Conquest).
    pub area_id: u16,
    /// Live capture count from `g_SaveData` (`0..=10`; `0`/`1` for creations).
    pub captured: u8,
}

impl ArenaMonsterEntry {
    /// Whether this entry is a capturable field fiend (not an Arena Creation).
    #[must_use]
    pub const fn is_capturable(&self) -> bool {
        (self.index as usize) < CAPTURABLE_LEN
            && self.area_id < AREA_ORIGINAL
    }
}

/// Snapshot of the save's Monster Arena captures and unlock flags.
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct ArenaCaptures {
    pub update: u32,
    pub flags: u16,
    pub unlock_quest: u8,
    pub entries: Vec<ArenaMonsterEntry>,
}

/// Reads the capture count (`0..=10`) of capture slot `capture_index` the way
/// the game does (`MsGetMonsterCapture`, `0x00790af0`), clamped to
/// [`MAX_CAPTURES`] (`ffx_battle::save::CAPTURE_MAX`) against corrupt save bytes.
#[must_use]
pub fn read_capture_count(mem: &impl Mem, capture_index: u16) -> u8 {
    let raw = ms_get_monster_capture(mem, u32::from(capture_index));
    u8::try_from(raw).unwrap_or(MAX_CAPTURES).min(MAX_CAPTURES)
}

/// Reads entry `index` (`0..139`) from `0x00c86708` paired with its live
/// capture count. Returns `None` if `index >= 139`.
#[must_use]
pub fn read_entry(mem: &impl Mem, index: u16) -> Option<ArenaMonsterEntry> {
    if usize::from(index) >= MONSTER_LIST_LEN {
        return None;
    }
    let at = mem.rebase(MONSTER_LIST_ADDR).wrapping_add(u32::from(index) * 8);
    let monster_id: u16 = mem.read(at);
    let species_id: u16 = mem.read(at.wrapping_add(2));
    let area_id: u16 = mem.read(at.wrapping_add(4));
    let captured = read_capture_count(mem, index);
    Some(ArenaMonsterEntry {
        index,
        monster_id,
        species_id,
        area_id,
        captured,
    })
}

/// Allocation-free reader for the 139-entry arena table (`0x00c86708`) and
/// clamped save capture counts (`CAPTURES`). Shared with lane B291
/// (`capture-helper`). Returns `false` and zeroes `out` when the arena table is
/// unmapped or all zero.
///
/// Callers reading live game state should also gate on `snap.save.valid` (or
/// [`is_valid`]) so title-screen reads do not treat zeroed save memory as a
/// loaded save.
#[must_use]
pub fn read_table_and_captures(
    mem: &impl Mem,
    out: &mut [ArenaMonsterEntry; MONSTER_LIST_LEN],
) -> bool {
    let base = mem.rebase(MONSTER_LIST_ADDR);
    let mut any_entry = false;
    for (i, slot) in out.iter_mut().enumerate() {
        #[allow(clippy::cast_possible_truncation)] // i < MONSTER_LIST_LEN (139)
        let idx = i as u16;
        let at = base.wrapping_add(u32::from(idx) * 8);
        let monster_id: u16 = mem.read(at);
        let species_id: u16 = mem.read(at.wrapping_add(2));
        let area_id: u16 = mem.read(at.wrapping_add(4));
        any_entry |= monster_id != 0 || area_id != 0;
        *slot = ArenaMonsterEntry {
            index: idx,
            monster_id,
            species_id,
            area_id,
            captured: read_capture_count(mem, idx),
        };
    }
    if !any_entry {
        out.fill(ArenaMonsterEntry::default());
        return false;
    }
    true
}

/// Reads all 139 entries and the Monster Arena unlock flags from `mem`.
/// Sets [`FLAG_VALID`] only when the arena table at `0x00c86708` is populated.
#[must_use]
pub fn read_all(mem: &impl Mem, update: u32) -> ArenaCaptures {
    let mut table = [ArenaMonsterEntry::default(); MONSTER_LIST_LEN];
    let has_table = read_table_and_captures(mem, &mut table);
    let entries = table.to_vec();
    let event_base = ms_get_save_event_flag(mem);
    let event0 = if event_base != 0 {
        mem.read::<u8>(event_base)
    } else {
        0
    };
    let mut flags = if has_table { FLAG_VALID } else { 0 };
    if event0 & 0x01 != 0 {
        flags |= FLAG_ARENA_UNLOCKED;
    }
    if event0 & 0x02 != 0 {
        flags |= FLAG_AREA_CONQUEST;
    }
    if event0 & 0x04 != 0 {
        flags |= FLAG_SPECIES_CONQUEST;
    }
    if event0 & 0x08 != 0 {
        flags |= FLAG_ORIGINAL;
    }
    let unlock_quest: u8 = mem.read(mem.rebase(UNLOCK_QUEST_ADDR));
    ArenaCaptures {
        update,
        flags,
        unlock_quest,
        entries,
    }
}

/// Finds the arena list entry for battle/kernel `monster_id` (`1..=318`).
#[must_use]
pub fn find_by_monster_id(
    entries: &[ArenaMonsterEntry],
    monster_id: u16,
) -> Option<ArenaMonsterEntry> {
    entries.iter().copied().find(|e| e.monster_id == monster_id)
}

/// Counts `(met, total)` monsters belonging to `area_id` with at least
/// `min_count` captures, matching `AtelCheckCaptMonster(1, area_id, min)`:
/// pass `min_count = 1` for the Area Conquest unlock rule (at least once each)
/// or `min_count = MAX_CAPTURES` (10) for full capture completion.
/// Returns `(0, 0)` when `area_id == 0`.
#[must_use]
pub fn area_progress(entries: &[ArenaMonsterEntry], area_id: u16, min_count: u8) -> (u16, u16) {
    if area_id == 0 {
        return (0, 0);
    }
    let mut met = 0u16;
    let mut total = 0u16;
    for e in entries {
        if e.area_id == area_id {
            total = total.saturating_add(1);
            if e.captured >= min_count {
                met = met.saturating_add(1);
            }
        }
    }
    (met, total)
}

/// Area Conquest progress for `area_id` (`2..=14`): `(captured >= 1, total)`,
/// matching FFX's `nagi0700` check `AtelCheckCaptMonster(1, area_id, 1)`.
#[must_use]
pub fn area_conquest_progress(entries: &[ArenaMonsterEntry], area_id: u16) -> (u16, u16) {
    area_progress(entries, area_id, 1)
}

/// Counts `(met, total)` monsters belonging to Species Conquest group
/// `species_id` (`1001..=1015`) with at least `min_count` captures, matching
/// `AtelCheckCaptMonster(0, species_id, min)`. Returns `(0, 0)` for `0` or
/// [`SPECIES_NONE`] (`1000`).
#[must_use]
pub fn species_progress(
    entries: &[ArenaMonsterEntry],
    species_id: u16,
    min_count: u8,
) -> (u16, u16) {
    if species_id == 0 || species_id == SPECIES_NONE {
        return (0, 0);
    }
    let mut met = 0u16;
    let mut total = 0u16;
    for e in entries {
        if e.species_id == species_id {
            total = total.saturating_add(1);
            if e.captured >= min_count {
                met = met.saturating_add(1);
            }
        }
    }
    (met, total)
}

/// Encodes [`ArenaCaptures`] into the fixed-size `"FXAC"` v1 wire buffer.
#[must_use]
pub fn encode(state: &ArenaCaptures) -> Vec<u8> {
    let mut out = vec![0u8; BYTES];
    out[0..4].copy_from_slice(&MAGIC);
    out[4..6].copy_from_slice(&VERSION.to_le_bytes());
    out[6..8].copy_from_slice(&state.flags.to_le_bytes());
    out[8..12].copy_from_slice(&state.update.to_le_bytes());
    let count = state.entries.len().min(MONSTER_LIST_LEN);
    out[12..14].copy_from_slice(&(count as u16).to_le_bytes());
    out[14] = MAX_CAPTURES;
    out[15] = state.unlock_quest;
    for (i, e) in state.entries.iter().take(count).enumerate() {
        let base = HEADER_BYTES + i * ENTRY_BYTES;
        out[base..base + 2].copy_from_slice(&e.index.to_le_bytes());
        out[base + 2..base + 4].copy_from_slice(&e.monster_id.to_le_bytes());
        out[base + 4..base + 6].copy_from_slice(&e.species_id.to_le_bytes());
        out[base + 6..base + 8].copy_from_slice(&e.area_id.to_le_bytes());
        out[base + 8] = e.captured;
    }
    out
}

/// Self-checks only: whether `--selftest-arena` is in the process arguments.
#[must_use]
pub fn self_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref()
            .to_str()
            .is_some_and(|s| s == "--selftest-arena" || s.starts_with("--selftest-arena="))
    })
}

/// Self-checks only: seeds Monster Arena quest/unlock flags and sample captures
/// on a developer save so all screens (capture list, area select, fiend select,
/// conquests, original, fight confirmation) can be verified without owner saves.
/// Refused unless `self_check` is true (`--selftest-arena`).
pub fn seed_for_self_check(
    mem: &mut impl Mem,
    unlocked: bool,
    self_check: bool,
) -> Result<String, String> {
    if !self_check {
        return Err("arena seed refused: no --selftest-arena is running".into());
    }
    // Set ProgressionFlagsMonsterArenaUnlockQuest (0x009f) so the keeper offers
    // the post-intro menu (1 = quest accepted, 2 = unlocked/completed).
    let quest_at = mem.rebase(UNLOCK_QUEST_ADDR);
    let event_base = ms_get_save_event_flag(mem);
    if unlocked {
        // Mark Calm Lands quest completed & all 4 arena unlock bits (Arena, Area, Species, Original).
        // ProgressionFlagsMonsterArenaUnlockQuest (0x009f): 0x01 = met keeper, 0x02 = accepted quest,
        // 0x08 = completed Calm Lands quest (unlocked Monster Arena battles).
        mem.write(quest_at, 0x0bu8);
        if event_base != 0 {
            let prev: u8 = mem.read(event_base);
            mem.write(event_base, prev | 0x0fu8);
        }
        // Sample captures:
        // - Besaid: Dingo (idx 8) = 3, Condor (idx 15) = 1, Water Flan (idx 27) = 0 (tests "not caught" dialog!)
        // - Calm Lands: Skoll (idx 13) = 4, Nebiros (idx 33) = 2, Flame Flan (idx 19) = 1
        // - Area Conquest: Stratoavis (idx 120) = 1
        // - Species Conquest: Fenrir (idx 112) = 1
        // - Original: Earth Eater (idx 104) = 1
        let samples: &[(u32, u8)] = &[
            (8, 3),
            (15, 1),
            (27, 0),
            (13, 4),
            (33, 2),
            (19, 1),
            (120, 1),
            (112, 1),
            (104, 1),
        ];
        let cap_base = CAPTURES.ptr(mem).addr;
        for &(idx, count) in samples {
            mem.write(cap_base.wrapping_add(idx), count);
        }
        Ok("seeded unlocked Monster Arena flags and sample captures for --selftest-arena".into())
    } else {
        // Pre-unlock state: quest accepted (bit 0+1), EventFlags bit 0 clear, 2 Calm Lands captures.
        mem.write(quest_at, 0x03u8);
        if event_base != 0 {
            let prev: u8 = mem.read(event_base);
            mem.write(event_base, prev & !0x01u8);
        }
        let cap_base = CAPTURES.ptr(mem).addr;
        mem.write(cap_base.wrapping_add(13), 4u8); // Skoll
        mem.write(cap_base.wrapping_add(33), 2u8); // Nebiros
        Ok("seeded pre-unlock Monster Arena capture list for --selftest-arena".into())
    }
}

struct Cache {
    state: ArenaCaptures,
    encoded: Vec<u8>,
    last_sig: [u8; MONSTER_LIST_LEN + 2],
}

impl Default for Cache {
    fn default() -> Self {
        Self {
            state: ArenaCaptures::default(),
            encoded: vec![0u8; BYTES],
            last_sig: [0xff; MONSTER_LIST_LEN + 2],
        }
    }
}

static VALID: AtomicBool = AtomicBool::new(false);

fn cache() -> &'static Mutex<Cache> {
    static C: OnceLock<Mutex<Cache>> = OnceLock::new();
    C.get_or_init(|| Mutex::new(Cache::default()))
}

pub fn reset() {
    VALID.store(false, Ordering::Release);
    *cache().lock().unwrap_or_else(PoisonError::into_inner) = Cache::default();
}

#[must_use]
pub fn is_valid() -> bool {
    VALID.load(Ordering::Acquire)
}

/// Returns the latest decoded capture snapshot (for native consumers such as B291).
#[must_use]
pub fn state() -> ArenaCaptures {
    cache()
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .state
        .clone()
}

/// Copies the pre-encoded `"FXAC"` v1 wire buffer directly into `out` without
/// allocating, returning the byte count written (0 if invalid or short buffer).
#[must_use]
pub fn copy_encoded(out: &mut [u8]) -> usize {
    if out.len() < BYTES || !is_valid() {
        return 0;
    }
    let guard = cache().lock().unwrap_or_else(PoisonError::into_inner);
    if guard.encoded.len() != BYTES {
        return 0;
    }
    out[..BYTES].copy_from_slice(&guard.encoded);
    BYTES
}

#[must_use]
pub fn encoded() -> Vec<u8> {
    cache()
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .encoded
        .clone()
}

/// Registers the update-boundary observer on `shared`.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        if !snap.save.valid {
            if VALID.swap(false, Ordering::AcqRel) {
                let mut guard = cache().lock().unwrap_or_else(PoisonError::into_inner);
                guard.last_sig.fill(0xff);
            }
            return;
        }
        let Some(arena) = weak.upgrade() else {
            return;
        };
        if !arena.is_mapped(MONSTER_LIST_ADDR, 2) {
            return;
        }
        let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            step(&arena, snap.update);
        }));
    }));
}

fn step(arena: &Arc<Arena>, update: u32) {
    let src = Overlay::new(arena);
    // Quick check that the monster list table is mapped and non-zero.
    let first_id: u16 = src.read(src.rebase(MONSTER_LIST_ADDR));
    if first_id == 0 {
        return;
    }
    let mut sig = [0u8; MONSTER_LIST_LEN + 2];
    let cap_base = CAPTURES.ptr(&src).addr;
    src.read_bytes(cap_base, &mut sig[..MONSTER_LIST_LEN]);
    let event_base = ms_get_save_event_flag(&src);
    sig[MONSTER_LIST_LEN] = if event_base != 0 {
        src.read::<u8>(event_base)
    } else {
        0
    };
    sig[MONSTER_LIST_LEN + 1] = src.read::<u8>(src.rebase(UNLOCK_QUEST_ADDR));

    let mut guard = cache().lock().unwrap_or_else(PoisonError::into_inner);
    if VALID.load(Ordering::Relaxed) && guard.last_sig == sig {
        return;
    }
    let state = read_all(&src, update);
    guard.encoded = encode(&state);
    guard.state = state;
    guard.last_sig = sig;
    VALID.store(true, Ordering::Release);
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    struct FakeMem {
        bytes: BTreeMap<u32, u8>,
    }

    impl FakeMem {
        fn new() -> Self {
            Self {
                bytes: BTreeMap::new(),
            }
        }
        fn w8(&mut self, addr: u32, v: u8) {
            self.bytes.insert(addr, v);
        }
        fn w16(&mut self, addr: u32, v: u16) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.w8(addr + i as u32, b);
            }
        }
        fn put_entry(&mut self, index: u16, monster_id: u16, species_id: u16, area_id: u16, cap: u8) {
            let at = MONSTER_LIST_ADDR + u32::from(index) * 8;
            self.w16(at, monster_id);
            self.w16(at + 2, species_id);
            self.w16(at + 4, area_id);
            self.w16(at + 6, 0);
            self.w8(CAPTURES.sym + u32::from(index), cap);
        }
    }

    impl Mem for FakeMem {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            for (i, b) in out.iter_mut().enumerate() {
                *b = self.bytes.get(&addr.wrapping_add(i as u32)).copied().unwrap_or(0);
            }
        }
        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            for (i, &b) in data.iter().enumerate() {
                self.bytes.insert(addr.wrapping_add(i as u32), b);
            }
        }
        fn image_base(&self) -> u32 {
            ffx_bridge::IMAGE_BASE
        }
    }

    #[test]
    fn reads_entries_counts_progress_and_encodes_fxac() {
        let mut mem = FakeMem::new();
        mem.put_entry(8, 9, 1003, 2, 3); // Besaid Dingo
        mem.put_entry(15, 16, 1004, 2, 10); // Besaid Condor
        mem.put_entry(27, 28, 1006, 2, 0); // Besaid Water Flan
        mem.put_entry(120, 300, 1000, AREA_AREA_CONQUEST, 1); // Stratoavis
        // EventFlags bit 0 + bit 1 (Arena + Area Conquest)
        let ev = ms_get_save_event_flag(&mem);
        mem.w8(ev, 0x03);
        mem.w8(UNLOCK_QUEST_ADDR, 0x07);

        let snap = read_all(&mem, 42);
        assert_eq!(snap.entries.len(), MONSTER_LIST_LEN);
        assert_eq!(snap.update, 42);
        assert_eq!(snap.flags, FLAG_VALID | FLAG_ARENA_UNLOCKED | FLAG_AREA_CONQUEST);
        assert_eq!(snap.unlock_quest, 0x07);

        assert_eq!(read_capture_count(&mem, 8), 3);
        assert_eq!(read_capture_count(&mem, 15), 10);
        assert_eq!(read_capture_count(&mem, 27), 0);
        assert!(read_entry(&mem, 139).is_none());

        let dingo = find_by_monster_id(&snap.entries, 9).expect("Dingo found");
        assert_eq!((dingo.index, dingo.species_id, dingo.area_id, dingo.captured), (8, 1003, 2, 3));
        assert!(dingo.is_capturable());

        let creation = find_by_monster_id(&snap.entries, 300).expect("creation found");
        assert!(!creation.is_capturable());

        assert_eq!(area_progress(&snap.entries, 2, 1), (2, 3));
        assert_eq!(area_conquest_progress(&snap.entries, 2), (2, 3));
        assert_eq!(area_progress(&snap.entries, 2, 10), (1, 3));
        assert_eq!(area_progress(&snap.entries, 0, 1), (0, 0));
        assert_eq!(species_progress(&snap.entries, 1003, 1), (1, 1));
        assert_eq!(species_progress(&snap.entries, SPECIES_NONE, 1), (0, 0));
        assert_eq!(species_progress(&snap.entries, 0, 1), (0, 0));

        // Corrupt capture counts > MAX_CAPTURES are clamped to 10.
        mem.w8(CAPTURES.sym + 8, 200);
        assert_eq!(read_capture_count(&mem, 8), MAX_CAPTURES);
        let mut stack_buf = [ArenaMonsterEntry::default(); MONSTER_LIST_LEN];
        assert!(read_table_and_captures(&mem, &mut stack_buf));
        assert_eq!(stack_buf[8].captured, MAX_CAPTURES);
        mem.w8(CAPTURES.sym + 8, 3);

        // Unmapped / empty arena list returns false without setting FLAG_VALID.
        let empty = FakeMem::new();
        assert!(!read_table_and_captures(&empty, &mut stack_buf));
        assert_eq!(read_all(&empty, 1).flags & FLAG_VALID, 0);

        let wire = encode(&snap);
        assert_eq!(wire.len(), BYTES);
        assert_eq!(&wire[0..4], b"FXAC");
        assert_eq!(u16::from_le_bytes([wire[4], wire[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([wire[6], wire[7]]), snap.flags);
        assert_eq!(u32::from_le_bytes([wire[8], wire[9], wire[10], wire[11]]), 42);
        assert_eq!(u16::from_le_bytes([wire[12], wire[13]]), MONSTER_LIST_LEN as u16);
        assert_eq!(wire[14], MAX_CAPTURES);
        assert_eq!(wire[15], 0x07);

        let off8 = HEADER_BYTES + 8 * ENTRY_BYTES;
        assert_eq!(u16::from_le_bytes([wire[off8], wire[off8 + 1]]), 8);
        assert_eq!(u16::from_le_bytes([wire[off8 + 2], wire[off8 + 3]]), 9);
        assert_eq!(u16::from_le_bytes([wire[off8 + 4], wire[off8 + 5]]), 1003);
        assert_eq!(u16::from_le_bytes([wire[off8 + 6], wire[off8 + 7]]), 2);
        assert_eq!(wire[off8 + 8], 3);
    }

    #[test]
    fn seed_refuses_outside_self_check_and_sets_flags_inside() {
        assert!(self_check_running(["ffxu", "--selftest-arena"]));
        assert!(self_check_running(["ffxu", "--selftest-arena=unlocked"]));
        assert!(!self_check_running(["ffxu", "--selftest-arenax"]));
        assert!(!self_check_running(["ffxu", "--devsave=82"]));
        assert!(!self_check_running(["ffxu", "--selftest-shop=item"]));

        let mut mem = FakeMem::new();
        assert!(seed_for_self_check(&mut mem, true, false).is_err());
        assert!(seed_for_self_check(&mut mem, true, true).is_ok());
        let snap = read_all(&mem, 1);
        assert_ne!(snap.flags & FLAG_ARENA_UNLOCKED, 0);
        assert_ne!(snap.flags & FLAG_ORIGINAL, 0);
        assert_eq!(snap.unlock_quest, 0x0b);
        assert_eq!(read_capture_count(&mem, 8), 3);
        assert_eq!(read_capture_count(&mem, 27), 0);

        assert!(seed_for_self_check(&mut mem, false, true).is_ok());
        let snap2 = read_all(&mem, 2);
        assert_eq!(snap2.flags & FLAG_ARENA_UNLOCKED, 0);
        assert_eq!(snap2.unlock_quest, 0x03);
    }
}
