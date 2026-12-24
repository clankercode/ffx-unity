// SPDX-License-Identifier: MIT OR Apache-2.0
//! Lane B400 (completionist): read-only completion state of a save, and the NavMap's selected destination.
//!
//! Every read below is one of the saves' own bytes or the running event's own variable table; nothing is written to
//! the game. The save offsets are all relative to `g_SaveData` (`0x0112_ca90`); ATEL storage 0 starts `+0x1ec` later
//! (`g_SaveData + 0xc7c` = storage-0 `0xa90`, and so on). A field whose source is not verified in the research is
//! not read: it is left out of the groups the mod shows and named in the lane's report. The aeons are the one
//! group outside `g_SaveData`: the party save (`g_PlySave`, `0x0113_205c`) keeps a slot each, and its flag byte
//! says whether the aeon can be summoned and ever did.
//!
//! `ffxu_completion_read` hands the caller one [`Record`] (see `native/include/ffx_unity_completion.h`). The record
//! carries a 64-bit fingerprint (FNV-1a over every byte read): a caller that sees the same fingerprint again needs
//! to build nothing.
//!
//! The NavMap (`hi/hiku2100`, map 382) builds its destination list from `v18` (destination ids) and keeps the cursor
//! row in `v7` and the last row index in `v16`; a destination id picks the destination's map in worker 9's dispatch
//! (`l255`, the constants extracted below). Those variables live in the event's variable table, read the way the VM
//! reads them (`AtelGetVarAdrs`), the same helper [`crate::lightning`] uses for the Thunder Plains' counters.

use crate::battle::Source;
use crate::save_editor::{AEON_COUNT, AEON_FIRST, PLY_FLAGS, PLY_FLAG_JOIN, PLY_FLAG_JOINED, PLY_SAVE, PLY_SAVE_SIZE};
use ffx_script::vm::{block, ctrl, header, var};

/// `g_SaveData`.
pub const SAVE_DATA: u32 = 0x0112_ca90;
/// ATEL storage 0 starts this far into the save (`g_SaveData + 0x1ec`).
#[allow(dead_code)] // The C# side reads this offset; the tests pin it here.
pub const STORAGE0: u32 = 0x1ec;

/// Al Bhed primers discovered: `u32` at save `+0x3d10`, bit `n` = primer `n + 1`.
pub const PRIMERS: u32 = 0x3d10;
/// Primers found count: `u8` at `+0xc4c`.
pub const PRIMER_COUNT: u32 = 0xc4c;
/// Celestial Mirror upgraded (`u8` at `+0xc38`; 1 after the upgrade scene).
pub const CELESTIAL_MIRROR: u32 = 0xc38;
/// Celestial weapons: acquired (`+0xc39`), half-powered (`+0xc6c`), fully powered (`+0xc6d`), bit per character.
pub const CELESTIAL_ACQUIRED: u32 = 0xc39;
pub const CELESTIAL_HALF: u32 = 0xc6c;
pub const CELESTIAL_FULL: u32 = 0xc6d;
/// Optional aeons: `u8` at `+0xc7b`, bit 0 Anima, bit 1 Yojimbo, bit 2 Magus Sisters.
pub const OPTIONAL_AEONS: u32 = 0xc7b;
/// Dark aeons: `u8[8]` at `+0xc89` in the order Valefor, Ifrit, Ixion, Shiva, Bahamut, Yojimbo, Anima, Magus
/// Sisters; bit `0x80` set = beaten.
pub const DARK_AEONS: u32 = 0xc89;
/// Penance: `u8` at `+0xc91` == 1.
pub const PENANCE: u32 = 0xc91;
/// Cloister / Destruction Sphere treasures: `u8` at `+0xc5c`, bits Besaid `0x01`, Kilika `0x02`, Djose `0x04`,
/// Macalania `0x08`, Bevelle `0x10`, Zanarkand `0x20`.
pub const CLOISTER_CHESTS: u32 = 0xc5c;
/// Lightning dodges: three `u16`s at `+0x3fc`: bolts, bolts dodged, best streak.
pub const LIGHTNING: u32 = 0x3fc;
/// Chocobo course clears: `u8` at `+0x27b` (bits `0x02`, `0x08`, `0x10`, `0x20`).
pub const CHOCOBO_CLEARS: u32 = 0x27b;
/// Chocobo trainer records: 4 courses x 3 bytes (min, sec, tenths) at `+0x294`.
pub const CHOCOBO_RECORDS: u32 = 0x294;
/// Cactuar village quest state: `u8` at storage-0 `+0xa97` = save `+0xc83`.
pub const CACTUAR: u32 = 0xc83;
/// Airship discovered-destination bits: `u16` at `+0xc81` (mask `0x07f5`).
pub const AIRSHIP_FOUND: u32 = 0xc81;
/// Monster Arena capture counts: `u8[139]` at `+0x420c`.
pub const CAPTURES: u32 = 0x420c;
/// Capture slot count in [`CAPTURES`].
#[allow(dead_code)] // The C# side reads the captures block with its own count; the tests pin it here.
pub const CAPTURE_SLOTS: u32 = 139;
/// Key items: 8 `u16`s at `+0x448c`.
pub const KEY_ITEMS: u32 = 0x448c;
/// Story progress: `u16` at storage-0 `+0xa00` = save `+0xbec`.
pub const STORY: u32 = 0x1ec + 0xa00;
/// Jecht Sphere flags: `u8[2]` at storage-0 `+0xa90` = save `+0xc7c`.
pub const JECHT_FLAGS: u32 = 0x1ec + 0xa90;
/// Story value at which the tenth Jecht Sphere is held ([`crate::jecht_spheres::TENTH_STORY`]).
pub const JECHT_TENTH_STORY: u16 = crate::jecht_spheres::TENTH_STORY;
/// Blitzball league wins: `u16` at `+0x1752`.
pub const BLITZ_LEAGUE_WINS: u32 = 0x1752;

/// The aeons' own bytes: `g_PlySave` (`0x0113_205c`, `0x94` a slot) slots `8..=17` are Valefor, Ifrit, Ixion,
/// Shiva, Bahamut, Anima, Yojimbo and the three Magus Sisters; a slot's flags at `+0x2c` say whether the aeon can
/// be summoned (bit 0, `MsGetSavePlyJoin`) and ever did (bit 4, `MsGetSavePlyJoined`): the two bits
/// `MsDebugFullSummon` sets, the bytes `save_editor.rs` reads for `ffxu.save.party().aeons`. The developer
/// save files are long enough to carry the block too, so a file-backed source reads the flags the save's story
/// set (none before the first aeon).
const AEON_HELD: u8 = PLY_FLAG_JOIN | PLY_FLAG_JOINED;

/// Dark aeon names in [`Record::dark_aeons`] order.
#[allow(dead_code)] // The C# side carries its own table; the tests pin the order here.
pub const DARK_AEON_IDS: [&str; 8] = [
    "dark_valefor", "dark_ifrit", "dark_ixion", "dark_shiva", "dark_bahamut", "dark_yojimbo", "dark_anima",
    "dark_magus_sisters",
];
/// Cloister treasure ids in [`Record::cloister_chests`] bit order.
#[allow(dead_code)] // The C# side carries its own table; the tests pin the order here.
pub const CLOISTER_IDS: [&str; 6] = ["besaid", "kilika", "djose", "macalania", "bevelle", "zanarkand"];

/// One save's completion bytes, as the C ABI hands it out. Matches `ffxu_completion_record` in
/// `native/include/ffx_unity_completion.h`.
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Record {
    /// 1 when the save bytes could be read; 0 otherwise (the rest is zero then).
    pub valid: u32,
    /// FNV-1a 64 over every byte read.
    pub fingerprint: u64,
    pub primers_mask: u32,
    pub primers_count: u8,
    pub celestial_mirror: u8,
    pub celestial_acquired: u8,
    pub celestial_half: u8,
    pub celestial_full: u8,
    pub optional_aeons: u8,
    pub penance: u8,
    pub cloister_chests: u8,
    pub cactuar: u8,
    pub chocobo_clears: u8,
    pub airship_found: u16,
    pub jecht_flags: u16,
    pub jecht_taken: u8,
    pub jecht_total: u8,
    pub dark_aeons: [u8; 8],
    pub lightning: [u16; 3],
    pub chocobo_records: [u8; 12],
    pub captures: [u8; 139],
    pub key_items: [u16; 8],
    pub story: u16,
    pub blitz_league_wins: u16,
    /// `g_PlySave` `+0x2c` of slots 8..=17 (the aeons): bit 0 can be summoned, bit 4 ever was; 0 when unreadable.
    pub aeon_flags: [u8; AEON_COUNT as usize],
}

impl Default for Record {
    fn default() -> Self {
        Self {
            valid: 0,
            fingerprint: 0,
            primers_mask: 0,
            primers_count: 0,
            celestial_mirror: 0,
            celestial_acquired: 0,
            celestial_half: 0,
            celestial_full: 0,
            optional_aeons: 0,
            penance: 0,
            cloister_chests: 0,
            cactuar: 0,
            chocobo_clears: 0,
            airship_found: 0,
            jecht_flags: 0,
            jecht_taken: 0,
            jecht_total: 10,
            dark_aeons: [0; 8],
            lightning: [0; 3],
            chocobo_records: [0; 12],
            captures: [0; 139],
            key_items: [0; 8],
            story: 0,
            blitz_league_wins: 0,
            aeon_flags: [0; AEON_COUNT as usize],
        }
    }
}

#[allow(dead_code)] // The Lua view counts in C#; these helpers pin the rules in the tests.
impl Record {
    /// How many of the 26 primers were found.
    #[must_use]
    pub fn primer_done(&self) -> u8 {
        u8::try_from((self.primers_mask & 0x03ff_ffff).count_ones()).unwrap_or(0)
    }

    /// How many celestial weapons are fully powered (mask `0x7f`).
    #[must_use]
    pub fn celestial_acquired_count(&self) -> u8 {
        u8::try_from((self.celestial_acquired & 0x7f).count_ones()).unwrap_or(0)
    }
    #[must_use]
    pub fn celestial_half_count(&self) -> u8 {
        u8::try_from((self.celestial_half & 0x7f).count_ones()).unwrap_or(0)
    }
    #[must_use]
    pub fn celestial_full_count(&self) -> u8 {
        u8::try_from((self.celestial_full & 0x7f).count_ones()).unwrap_or(0)
    }

    /// How many optional aeons are held.
    #[must_use]
    pub fn optional_aeon_count(&self) -> u8 {
        u8::try_from((self.optional_aeons & 0x07).count_ones()).unwrap_or(0)
    }

    /// How many dark aeons are beaten (bit `0x80` of each byte).
    #[must_use]
    pub fn dark_aeon_count(&self) -> u8 {
        u8::try_from(self.dark_aeons.iter().filter(|b| **b & 0x80 != 0).count()).unwrap_or(0)
    }

    /// How many cloister treasures are taken.
    #[must_use]
    pub fn cloister_count(&self) -> u8 {
        u8::try_from((self.cloister_chests & 0x3f).count_ones()).unwrap_or(0)
    }

    /// Species with at least one capture.
    #[must_use]
    pub fn captures_seen(&self) -> u16 {
        u16::try_from(self.captures.iter().filter(|&&c| c > 0).count()).unwrap_or(0)
    }

    /// Species captured up to the cap (10).
    #[must_use]
    pub fn captures_maxed(&self) -> u16 {
        u16::try_from(self.captures.iter().filter(|&&c| c >= 10).count()).unwrap_or(0)
    }

    /// Jecht Spheres held: the nine placed flags plus the story's tenth.
    #[must_use]
    pub fn jecht_count(&self) -> u8 {
        let placed = u8::try_from((self.jecht_flags & 0x01ff).count_ones()).unwrap_or(0);
        placed + u8::from(self.story >= JECHT_TENTH_STORY)
    }

    /// Chocobo courses cleared (bits `0x02`, `0x08`, `0x10`, `0x20`).
    #[must_use]
    pub fn chocobo_count(&self) -> u8 {
        u8::try_from((self.chocobo_clears & 0x3a).count_ones()).unwrap_or(0)
    }

    /// Airship discovered destinations (`+0xc81 & 0x07f5`).
    #[must_use]
    pub fn airship_count(&self) -> u8 {
        u8::try_from((self.airship_found & 0x07f5).count_ones()).unwrap_or(0)
    }

    /// How many of the eight aeons are obtained: one a slot for the first seven, the Magus Sisters once for
    /// their three.
    #[must_use]
    pub fn aeon_count(&self) -> u8 {
        let held = |slot: usize| self.aeon_flags[slot] & AEON_HELD != 0;
        let six = self.aeon_flags[..7].iter().filter(|f| **f & AEON_HELD != 0).count();
        u8::try_from(six + usize::from(held(7) || held(8) || held(9))).unwrap_or(0)
    }
}

/// FNV-1a 64 offset basis and prime.
const FNV_OFFSET: u64 = 0xcbf2_9ce4_8422_2325;
const FNV_PRIME: u64 = 0x0000_0100_0000_01b3;

struct Reader<'a, S: Source> {
    src: &'a S,
    hash: u64,
}

impl<S: Source> Reader<'_, S> {

    fn bytes(&mut self, at: u32, out: &mut [u8]) -> bool {
        if at == 0 || !self.src.read(at, out) {
            return false;
        }
        for b in out.iter() {
            self.hash ^= u64::from(*b);
            self.hash = self.hash.wrapping_mul(FNV_PRIME);
        }
        true
    }

    fn u8(&mut self, at: u32) -> Option<u8> {
        let mut b = [0u8; 1];
        self.bytes(at, &mut b).then_some(b[0])
    }

    fn u16(&mut self, at: u32) -> Option<u16> {
        let mut b = [0u8; 2];
        self.bytes(at, &mut b).then(|| u16::from_le_bytes(b))
    }

    fn u32(&mut self, at: u32) -> Option<u32> {
        let mut b = [0u8; 4];
        self.bytes(at, &mut b).then(|| u32::from_le_bytes(b))
    }
}

/// Reads the completion bytes of a save through `src`. Unmapped memory or a short read answers the invalid record.
#[must_use]
pub fn read<S: Source>(src: &S) -> Record {
    let mut r = Reader { src, hash: FNV_OFFSET };
    let base = SAVE_DATA;
    let Some(primers_mask) = r.u32(base + PRIMERS) else { return Record::default() };
    let mut rec = Record { valid: 1, primers_mask, ..Record::default() };
    rec.primers_count = r.u8(base + PRIMER_COUNT).unwrap_or(0);
    rec.celestial_mirror = r.u8(base + CELESTIAL_MIRROR).unwrap_or(0);
    rec.celestial_acquired = r.u8(base + CELESTIAL_ACQUIRED).unwrap_or(0);
    rec.celestial_half = r.u8(base + CELESTIAL_HALF).unwrap_or(0);
    rec.celestial_full = r.u8(base + CELESTIAL_FULL).unwrap_or(0);
    rec.optional_aeons = r.u8(base + OPTIONAL_AEONS).unwrap_or(0);
    let _ = r.bytes(base + DARK_AEONS, &mut rec.dark_aeons);
    rec.penance = r.u8(base + PENANCE).unwrap_or(0);
    rec.cloister_chests = r.u8(base + CLOISTER_CHESTS).unwrap_or(0);
    for (i, slot) in rec.lightning.iter_mut().enumerate() {
        *slot = r.u16(base + LIGHTNING + (i as u32) * 2).unwrap_or(0);
    }
    rec.chocobo_clears = r.u8(base + CHOCOBO_CLEARS).unwrap_or(0);
    let _ = r.bytes(base + CHOCOBO_RECORDS, &mut rec.chocobo_records);
    rec.cactuar = r.u8(base + CACTUAR).unwrap_or(0);
    rec.airship_found = r.u16(base + AIRSHIP_FOUND).unwrap_or(0);
    rec.jecht_flags = r.u16(base + JECHT_FLAGS).unwrap_or(0);
    rec.jecht_total = u8::try_from(crate::jecht_spheres::all_total()).unwrap_or(10);
    let _ = r.bytes(base + CAPTURES, &mut rec.captures);
    for (i, slot) in rec.key_items.iter_mut().enumerate() {
        *slot = r.u16(base + KEY_ITEMS + (i as u32) * 2).unwrap_or(0);
    }
    rec.story = r.u16(base + STORY).unwrap_or(0);
    rec.blitz_league_wins = r.u16(base + BLITZ_LEAGUE_WINS).unwrap_or(0);
    for (i, flags) in rec.aeon_flags.iter_mut().enumerate() {
        let slot = u32::from(AEON_FIRST) + u32::try_from(i).unwrap_or(u32::MAX);
        *flags = r.u8(PLY_SAVE + PLY_SAVE_SIZE * slot + PLY_FLAGS).unwrap_or(0);
    }
    rec.jecht_taken = rec.jecht_count(); // after story: the tenth counts only once story >= 1450
    rec.fingerprint = r.hash;
    rec
}

// ---- NavMap's selected destination (hi/hiku2100, map 382) --------------------------------------------------------

/// `g_EventName`: the running event's name (NUL-terminated ASCII, e.g. `hi/hiku2100`).
const EVENT_NAME: u32 = 0x023c_bc60;
const EVENT_NAME_BYTES: usize = 32;
/// The ctrl works (storage 0 base, the script block).
const CTRL_WORKS: u32 = 0x0132_5ba0;

/// The NavMap's cursor variable, the last-row variable and the available-destination array in `hiku2100` worker 9.
const ROW_VAR: u32 = 7;
const LAST_VAR: u32 = 16;
const LIST_VAR: u32 = 18;

/// Destination id -> the map worker 9's dispatch (`l255`) changes to for it. 0 only for id 12: the event's script
/// never lists it (its list order is 26, 16, 1, 2, 19, 20, 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11, 25, 18,
/// 13, 17, 14, 15).
pub const DEST_MAP: [u16; 27] = [
    0, 49, 19, 98, 123, 171, 131, 235, 243, 263, 215, 129, 0, 223, 259, 313, 255, 258, 208, 21, 21, 92, 22, 58, 254, 137,
    392,
];

/// The NavMap's selected destination, as the C ABI hands it out. Matches `ffxu_completion_navmap` in
/// `native/include/ffx_unity_completion.h`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct NavMap {
    /// 1 when `hi/hiku2100` runs and its variables were read.
    pub active: u32,
    /// The destination cursor row (`v7`, 0-based).
    pub row: i32,
    /// The last row index (`v16`): the list has `last_row + 1` rows.
    pub last_row: i32,
    /// The destination id at the cursor (`v18[row]`, 1..26).
    pub dest_id: i32,
    /// The map the destination leads to (`DEST_MAP[dest_id]`), or 0.
    pub map_id: i32,
}

/// The running event's script block and variable table.
pub(crate) struct Vars {
    block: u32,
    table: u32,
    storage0: u32,
}

impl Vars {
    pub(crate) fn find<S: Source>(src: &S) -> Option<Self> {
        let blk = rd_u32(src, CTRL_WORKS + ctrl::BLOCK)?;
        if blk == 0 || rd_u16(src, blk + block::WORKERS)? == 0 {
            return None;
        }
        let h0 = rd_u32(src, blk + block::HEADERS)?;
        let table = blk.wrapping_add(rd_u32(src, blk.wrapping_add(h0) + header::VARS)?);
        let storage0 = rd_u32(src, CTRL_WORKS + ctrl::STORAGE0)?;
        Some(Self { block: blk, table, storage0 })
    }

    fn descriptor<S: Source>(&self, src: &S, n: u32) -> Option<(u32, u32, u32)> {
        if n >= 256 {
            return None;
        }
        let word = rd_u32(src, self.table.wrapping_add(n * var::SIZE) + var::WORD)?;
        Some((word, var::kind(word), var::storage(word)))
    }

    fn base<S: Source>(&self, src: &S, storage: u32) -> Option<u32> {
        match storage {
            0 => (self.storage0 != 0).then_some(self.storage0),
            6 => Some(self.block.wrapping_add(rd_u32(src, self.block + block::STORAGE6)?)),
            _ => None,
        }
    }

    /// Variable `n`'s first element as `i32`.
    pub(crate) fn get<S: Source>(&self, src: &S, n: u32) -> Option<i32> {
        let (word, kind, storage) = self.descriptor(src, n)?;
        let at = self.base(src, storage)?.wrapping_add(var::offset(word));
        int_at(src, at, kind)
    }

    /// Where variable `n`'s first element is and its type, only for a variable of the event's own block (storage 6):
    /// the save's variables (storage 0) are never handed out to a writer. Lane menu-instant-select.
    pub(crate) fn own_location<S: Source>(&self, src: &S, n: u32) -> Option<(u32, u32)> {
        let (word, kind, storage) = self.descriptor(src, n)?;
        if storage != 6 {
            return None;
        }
        Some((self.base(src, storage)?.wrapping_add(var::offset(word)), kind))
    }

    /// Element `index` of variable `n` as `i32`.
    fn get_indexed<S: Source>(&self, src: &S, n: u32, index: u32) -> Option<i32> {
        let (word, kind, storage) = self.descriptor(src, n)?;
        let size = match kind {
            var::U8 | var::I8 => 1,
            var::U16 | var::I16 => 2,
            var::U32 | var::I32 => 4,
            _ => return None,
        };
        if index >= 1024 {
            return None;
        }
        let at = self.base(src, storage)?.wrapping_add(var::offset(word)).wrapping_add(index * size);
        int_at(src, at, kind)
    }
}

fn int_at<S: Source>(src: &S, at: u32, kind: u32) -> Option<i32> {
    match kind {
        var::U8 => rd::<1, S>(src, at).map(|b| i32::from(b[0])),
        var::I8 => Some(i32::from(i8::from_le_bytes(rd::<1, S>(src, at)?))),
        var::U16 => rd_u16(src, at).map(i32::from),
        var::I16 => rd::<2, S>(src, at).map(i16::from_le_bytes).map(i32::from),
        var::U32 => rd_u32(src, at).map(|v| v.cast_signed()),
        var::I32 => rd_u32(src, at).map(|v| v.cast_signed()),
        _ => None,
    }
}

fn rd<const N: usize, S: Source>(src: &S, addr: u32) -> Option<[u8; N]> {
    let mut b = [0u8; N];
    (addr != 0 && src.read(addr, &mut b)).then_some(b)
}

fn rd_u16<S: Source>(src: &S, addr: u32) -> Option<u16> {
    rd::<2, S>(src, addr).map(u16::from_le_bytes)
}

fn rd_u32<S: Source>(src: &S, addr: u32) -> Option<u32> {
    rd::<4, S>(src, addr).map(u32::from_le_bytes)
}

/// Whether the running event is `name` (its base name, e.g. `hiku2100` for `hi/hiku2100`).
pub(crate) fn event_is<S: Source>(src: &S, want: &[u8]) -> bool {
    let Some(name) = rd::<EVENT_NAME_BYTES, S>(src, EVENT_NAME) else { return false };
    let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
    name[..end].rsplit(|&b| b == b'/').next().unwrap_or(&name[..end]) == want
}

/// Reads the NavMap's selected destination out of the running event's variables. Anything else than
/// `hi/hiku2100`, a load in progress or unmapped memory answers the inactive selection.
#[must_use]
pub fn navmap<S: Source>(src: &S) -> NavMap {
    let Some(name) = rd::<EVENT_NAME_BYTES, S>(src, EVENT_NAME) else { return NavMap::default() };
    let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
    let base = name[..end].rsplit(|&b| b == b'/').next().unwrap_or(&name[..end]);
    if base != b"hiku2100" {
        return NavMap::default();
    }
    let Some(vars) = Vars::find(src) else { return NavMap::default() };
    let (Some(row), Some(last_row)) = (vars.get(src, ROW_VAR), vars.get(src, LAST_VAR)) else {
        return NavMap::default();
    };
    if row < 0 || last_row < 0 || row > last_row {
        return NavMap::default();
    }
    let Some(dest_id) = vars.get_indexed(src, LIST_VAR, row.cast_unsigned()) else { return NavMap::default() };
    if !(1..=26).contains(&dest_id) {
        return NavMap::default();
    }
    let map_id = i32::from(DEST_MAP[dest_id.cast_unsigned() as usize]);
    NavMap { active: 1, row, last_row, dest_id, map_id }
}

/// The NavMap's cursor alone (`v7`, `v16`), as the C ABI hands it out. Matches `ffxu_completion_navmap_cursor` in
/// `native/include/ffx_unity_completion.h`. Lane B587 (airship-game-menu-mouse): the game's own top menu
/// (List / Input / Search) keeps its cursor in the same `v7` with `v16 = 2`, before any destination list is filled,
/// so [`navmap`] (which needs `v18[row]`) reads it inactive.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct NavMapCursor {
    /// 1 when `hi/hiku2100` runs and `v7`, `v16` were read with `0 <= v7 <= v16`.
    pub active: u32,
    /// `v7`: the cursor row, 0-based.
    pub row: i32,
    /// `v16`: the last row index.
    pub last_row: i32,
}

/// Reads the NavMap event's cursor (`v7`) and last row (`v16`) whatever the list holds. Inactive for any other
/// event, a load in progress, unmapped memory or a row outside `0..=last_row`.
#[must_use]
pub fn navmap_cursor<S: Source>(src: &S) -> NavMapCursor {
    let Some(name) = rd::<EVENT_NAME_BYTES, S>(src, EVENT_NAME) else { return NavMapCursor::default() };
    let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
    let base = name[..end].rsplit(|&b| b == b'/').next().unwrap_or(&name[..end]);
    if base != b"hiku2100" {
        return NavMapCursor::default();
    }
    let Some(vars) = Vars::find(src) else { return NavMapCursor::default() };
    let (Some(row), Some(last_row)) = (vars.get(src, ROW_VAR), vars.get(src, LAST_VAR)) else {
        return NavMapCursor::default();
    };
    if row < 0 || last_row < 0 || row > last_row {
        return NavMapCursor::default();
    }
    NavMapCursor { active: 1, row, last_row }
}

/// The longest NavMap list [`navmap_list`] reads (the script lists at most 25 ids).
pub const NAVMAP_LIST_MAX: usize = 64;

/// Reads the NavMap's whole destination list (`v18[0..=v16]`, in the list's order) into `out` and returns its row
/// count. 0 (and `out` untouched) for anything [`navmap`] reads as inactive, a list longer than `out`, or a row whose
/// id is out of 1..=26, so a caller never gets part of a list. Lane B463b (airship-map-design): the board lists only
/// the rows this save's list holds, and drives the cursor straight to one.
#[must_use]
pub fn navmap_list<S: Source>(src: &S, out: &mut [u8]) -> usize {
    let nav = navmap(src);
    if nav.active == 0 {
        return 0;
    }
    let Ok(count) = usize::try_from(nav.last_row + 1) else { return 0 };
    let mut ids = [0u8; NAVMAP_LIST_MAX];
    if count > out.len() || count > ids.len() {
        return 0;
    }
    let Some(vars) = Vars::find(src) else { return 0 };
    for (row, id) in ids.iter_mut().enumerate().take(count) {
        let Some(dest) = u32::try_from(row).ok().and_then(|r| vars.get_indexed(src, LIST_VAR, r)) else { return 0 };
        let Ok(dest) = u8::try_from(dest) else { return 0 };
        if !(1..=26).contains(&dest) {
            return 0;
        }
        *id = dest;
    }
    out[..count].copy_from_slice(&ids[..count]);
    count
}

/// Region key of a NavMap destination id (the regions the mod's "Left in ..." window groups by). The mapping is
/// the airship destination -> region table of `.scratch/research/completionist/groups.md`.
#[must_use]
#[allow(dead_code)] // The C# side maps destination ids itself; the tests pin the table here.
pub fn region_of_dest(dest_id: i32) -> &'static str {
    match dest_id {
        1 => "baaj",
        2 | 19 | 20 | 22 | 26 => "besaid",
        3 => "kilika",
        4 => "luca",
        5 | 23 => "miihen",
        6 => "djose",
        21 | 24 => "mushroom",
        7 => "moonflow",
        8 => "guadosalam",
        9 => "thunder",
        10 => "macalania",
        11 | 25 => "bikanel",
        13 => "calm",
        14 => "gagazet",
        15 => "zanarkand",
        16 => "sin",
        18 => "bevelle",
        17 => "omega",
        _ => "",
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    struct Fake(BTreeMap<u32, u8>);

    impl Fake {
        fn new() -> Self {
            Self(BTreeMap::new())
        }
        fn put(&mut self, at: u32, bytes: &[u8]) {
            for (i, b) in bytes.iter().enumerate() {
                self.0.insert(at + i as u32, *b);
            }
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, o) in out.iter_mut().enumerate() {
                let Some(b) = self.0.get(&(addr + i as u32)) else { return false };
                *o = *b;
            }
            true
        }
    }

    fn save() -> Fake {
        // Only the bytes read are mapped: the save's completion block (plus the captures block at +0x420c is
        // mapped through +0x4300); anything outside stays unmapped.
        let mut f = Fake::new();
        f.put(SAVE_DATA, &[0u8; 0x4500]);
        f
    }

    #[test]
    fn primer_mask_counts_bits_and_follows_the_save() {
        let mut f = save();
        // primers I..VII = 0x7f (the developer save's word), plus XV and XXVI -> 9 bits.
        let word = 0x7fu32 | (1 << 14) | (1 << 25);
        f.put(SAVE_DATA + PRIMERS, &word.to_le_bytes());
        f.put(SAVE_DATA + PRIMER_COUNT, &[9]);
        let r = read(&f);
        assert_eq!(r.valid, 1);
        assert_eq!(r.primers_mask, word);
        assert_eq!(r.primers_count, 9);
        assert_eq!(r.primer_done(), 9);
        // an unchanged save reads the same fingerprint; one changed byte changes it
        assert_eq!(read(&f).fingerprint, r.fingerprint);
        f.put(SAVE_DATA + PRIMERS, &(word | 0x4000_0000).to_le_bytes());
        assert_ne!(read(&f).fingerprint, r.fingerprint, "out-of-range bits do not count but change the bytes");
        assert_eq!(read(&f).primer_done(), 9);
    }

    #[test]
    fn celestial_masks_count_each_stage() {
        let mut f = save();
        // Acquired: bit 0 Tidus, bit 2 Rikku, bit 5 Lulu (3 of 7). Half: Tidus + Rikku (2). Full: Tidus (1).
        f.put(SAVE_DATA + CELESTIAL_ACQUIRED, &[0b0010_0101]);
        f.put(SAVE_DATA + CELESTIAL_HALF, &[0b0000_0101]);
        f.put(SAVE_DATA + CELESTIAL_FULL, &[0b0000_0001]);
        f.put(SAVE_DATA + CELESTIAL_MIRROR, &[1]);
        let r = read(&f);
        assert_eq!(r.celestial_acquired_count(), 3);
        assert_eq!(r.celestial_half_count(), 2);
        assert_eq!(r.celestial_full_count(), 1);
        assert_eq!(r.celestial_mirror, 1);
        // bits outside the seven characters do not count
        f.put(SAVE_DATA + CELESTIAL_ACQUIRED, &[0xff]);
        assert_eq!(read(&f).celestial_acquired_count(), 7);
    }

    #[test]
    fn dark_aeons_use_bit_7_and_penance_is_its_own_byte() {
        let mut f = save();
        // beaten: Dark Valefor (0), Dark Ixion (2), Dark Bahamut (4); lower setup bits set must not count.
        f.put(SAVE_DATA + DARK_AEONS, &[0x80, 0x0f, 0x81, 0x7f, 0x80, 0x00, 0x00, 0x40]);
        f.put(SAVE_DATA + PENANCE, &[1]);
        let r = read(&f);
        assert_eq!(r.dark_aeon_count(), 3);
        assert_eq!(r.penance, 1);
        assert_eq!(r.dark_aeons[1], 0x0f, "raw bytes kept for the encounter setup");
    }

    #[test]
    fn jecht_spheres_count_nine_placed_bits_and_the_story_tenth() {
        let mut f = save();
        // bits 0, 2, 8 (the second byte's bit 0) = 3 placed; story below 1450: tenth not held.
        f.put(SAVE_DATA + JECHT_FLAGS, &[0b0000_0101, 0b0000_0001]);
        f.put(SAVE_DATA + STORY, &1449u16.to_le_bytes());
        let r = read(&f);
        assert_eq!(r.jecht_taken, 3);
        assert_eq!(r.jecht_count(), 3);
        assert_eq!(r.jecht_total, 10);
        // bit 1 of the second byte is Cid's own flag, not a sphere.
        f.put(SAVE_DATA + JECHT_FLAGS + 1, &[0b0000_0011]);
        assert_eq!(read(&f).jecht_count(), 3);
        // story 1450 holds the tenth; all nine placed bits plus the tenth = 10.
        f.put(SAVE_DATA + JECHT_FLAGS, &[0xff, 0x01]);
        f.put(SAVE_DATA + STORY, &1450u16.to_le_bytes());
        let r = read(&f);
        assert_eq!(r.jecht_count(), 10);
        assert_eq!(r.jecht_taken, 10);
    }

    #[test]
    fn optional_aeons_cloister_lightning_chocobo_cactuar_airship_counts() {
        let mut f = save();
        f.put(SAVE_DATA + OPTIONAL_AEONS, &[0b0000_0111]);
        f.put(SAVE_DATA + CLOISTER_CHESTS, &[0b0010_1011]); // Besaid, Kilika, Macalania, Zanarkand = 4
        let mut l = [0u8; 6]; l[0..2].copy_from_slice(&200u16.to_le_bytes()); l[2..4].copy_from_slice(&200u16.to_le_bytes()); f.put(SAVE_DATA + LIGHTNING, &l);
        f.put(SAVE_DATA + CHOCOBO_CLEARS, &[0xff]); // four course bits (0x3a) among all set
        f.put(SAVE_DATA + CACTUAR, &[18]);
        f.put(SAVE_DATA + AIRSHIP_FOUND, &0x07f5u16.to_le_bytes());
        let r = read(&f);
        assert_eq!(r.optional_aeon_count(), 3);
        assert_eq!(r.cloister_count(), 4);
        assert_eq!(r.lightning, [200, 200, 0]);
        assert_eq!(r.chocobo_count(), 4);
        assert_eq!(r.cactuar, 18);
        assert_eq!(r.airship_count(), 9);
        f.put(SAVE_DATA + OPTIONAL_AEONS, &[0b0000_1000]); // bit 3 is not an aeon
        assert_eq!(read(&f).optional_aeon_count(), 0);
    }

    #[test]
    fn arena_captures_count_species_seen_and_maxed() {
        let mut f = save();
        let mut caps = [0u8; 139];
        caps[0] = 10;
        caps[1] = 10;
        caps[2] = 3;
        caps[10] = 10;
        caps[138] = 1;
        f.put(SAVE_DATA + CAPTURES, &caps);
        let r = read(&f);
        assert_eq!(r.captures_seen(), 5);
        assert_eq!(r.captures_maxed(), 3);
        assert_eq!(r.captures[2], 3);
        assert_eq!(r.captures[138], 1);
    }

    #[test]
    fn aeons_come_from_the_party_save_flags() {
        // the fake maps the save block only: the party save outside it reads as "no aeon", not as invalid
        let plain = read(&save());
        assert_eq!(plain.valid, 1);
        assert_eq!(plain.aeon_count(), 0);
        let mut f = save();
        // Valefor summoned once (bit 4 only), Anima summonable (bit 0 only), the three Magus Sisters on both bits
        f.put(PLY_SAVE + PLY_SAVE_SIZE * 8 + PLY_FLAGS, &[PLY_FLAG_JOINED]);
        f.put(PLY_SAVE + PLY_SAVE_SIZE * 13 + PLY_FLAGS, &[PLY_FLAG_JOIN]);
        for slot in 15..=17u32 {
            f.put(PLY_SAVE + PLY_SAVE_SIZE * slot + PLY_FLAGS, &[AEON_HELD]);
        }
        let r = read(&f);
        assert_eq!(r.aeon_flags, [0x10, 0, 0, 0, 0, 0x01, 0, 0x11, 0x11, 0x11]);
        assert_eq!(r.aeon_count(), 3, "Valefor, Anima and the Sisters once");
        assert_ne!(r.fingerprint, plain.fingerprint, "the flags are part of the fingerprint");
    }

    #[test]
    fn unmapped_save_is_invalid() {
        let r = read(&Fake::new());
        assert_eq!(r.valid, 0);
        assert_eq!(r.primer_done(), 0);
    }

    // ModHost.Api44.cs (C#) reads the record by byte offset; keep the layout in step (B400).
    #[test]
    fn record_layout_matches_the_c_side_offsets() {
        assert_eq!(std::mem::size_of::<Record>(), 232);
        assert_eq!(std::mem::offset_of!(Record, valid), 0);
        assert_eq!(std::mem::offset_of!(Record, fingerprint), 8);
        assert_eq!(std::mem::offset_of!(Record, primers_mask), 16);
        assert_eq!(std::mem::offset_of!(Record, primers_count), 20);
        assert_eq!(std::mem::offset_of!(Record, celestial_mirror), 21);
        assert_eq!(std::mem::offset_of!(Record, celestial_acquired), 22);
        assert_eq!(std::mem::offset_of!(Record, celestial_half), 23);
        assert_eq!(std::mem::offset_of!(Record, celestial_full), 24);
        assert_eq!(std::mem::offset_of!(Record, optional_aeons), 25);
        assert_eq!(std::mem::offset_of!(Record, penance), 26);
        assert_eq!(std::mem::offset_of!(Record, cloister_chests), 27);
        assert_eq!(std::mem::offset_of!(Record, cactuar), 28);
        assert_eq!(std::mem::offset_of!(Record, chocobo_clears), 29);
        assert_eq!(std::mem::offset_of!(Record, airship_found), 30);
        assert_eq!(std::mem::offset_of!(Record, jecht_flags), 32);
        assert_eq!(std::mem::offset_of!(Record, jecht_taken), 34);
        assert_eq!(std::mem::offset_of!(Record, jecht_total), 35);
        assert_eq!(std::mem::offset_of!(Record, dark_aeons), 36);
        assert_eq!(std::mem::offset_of!(Record, lightning), 44);
        assert_eq!(std::mem::offset_of!(Record, chocobo_records), 50);
        assert_eq!(std::mem::offset_of!(Record, captures), 62);
        assert_eq!(std::mem::offset_of!(Record, key_items), 202);
        assert_eq!(std::mem::offset_of!(Record, story), 218);
        assert_eq!(std::mem::offset_of!(Record, blitz_league_wins), 220);
        assert_eq!(std::mem::offset_of!(Record, aeon_flags), 222);
        assert_eq!(std::mem::size_of::<NavMap>(), 20);
        assert_eq!(std::mem::offset_of!(NavMap, active), 0);
        assert_eq!(std::mem::offset_of!(NavMap, row), 4);
        assert_eq!(std::mem::offset_of!(NavMap, last_row), 8);
        assert_eq!(std::mem::offset_of!(NavMap, dest_id), 12);
        assert_eq!(std::mem::offset_of!(NavMap, map_id), 16);
    }

    // ---- NavMap selection ----------------------------------------------------------------------------------------

    const EVENT: u32 = EVENT_NAME;
    const BLK: u32 = 0x3000_0000;
    const STORAGE0: u32 = 0x2000_0000;
    const TABLE: u32 = BLK + 0x200;
    const HEADER0: u32 = BLK + 0x100;
    const ST6: u32 = BLK + 0x400;

    fn with_event(row: i32, last: i32, dests: &[i32], name: &[u8]) -> Fake {
        let mut f = Fake::new();
        let mut nm = [0u8; EVENT_NAME_BYTES];
        nm[..name.len().min(EVENT_NAME_BYTES)].copy_from_slice(&name[..name.len().min(EVENT_NAME_BYTES)]);
        f.put(EVENT, &nm);
        f.put(CTRL_WORKS + ctrl::BLOCK, &BLK.to_le_bytes());
        f.put(CTRL_WORKS + ctrl::STORAGE0, &STORAGE0.to_le_bytes());
        f.put(BLK + block::WORKERS, &1u16.to_le_bytes());
        f.put(BLK + block::HEADERS, &0x100u32.to_le_bytes());
        f.put(BLK + block::STORAGE6, &0x400u32.to_le_bytes());
        f.put(HEADER0 + header::VARS, &(TABLE - BLK).to_le_bytes());
        // v7 (row), v16 (last row): I16 in storage 6 at offset 0x10 and 0x12.
        f.put(TABLE + ROW_VAR * var::SIZE + var::WORD, &((var::I16 << 28) | (6 << 25) | 0x10).to_le_bytes());
        f.put(TABLE + LAST_VAR * var::SIZE + var::WORD, &((var::I16 << 28) | (6 << 25) | 0x12).to_le_bytes());
        f.put(ST6 + 0x10, &i16::try_from(row).unwrap_or(0).to_le_bytes());
        f.put(ST6 + 0x12, &i16::try_from(last).unwrap_or(0).to_le_bytes());
        // v18: U8 array in storage 6 at offset 0x40.
        f.put(TABLE + LIST_VAR * var::SIZE + var::WORD, &((var::U8 << 28) | (6 << 25) | 0x40).to_le_bytes());
        let bytes: Vec<u8> = dests.iter().map(|d| u8::try_from(*d).unwrap_or(0)).collect();
        f.put(ST6 + 0x40, &bytes);
        f
    }

    #[test]
    fn navmap_reads_row_destination_and_map() {
        let dests = [26, 16, 1, 2, 19, 20, 22, 3];
        let f = with_event(2, 7, &dests, b"hi/hiku2100");
        let n = navmap(&f);
        assert_eq!(n, NavMap { active: 1, row: 2, last_row: 7, dest_id: 1, map_id: 49 });
        // moving the cursor moves the destination and the map
        let f = with_event(5, 7, &dests, b"hi/hiku2100");
        let n = navmap(&f);
        assert_eq!((n.dest_id, n.map_id), (20, 21));
        assert_eq!(region_of_dest(n.dest_id), "besaid");
        // the last row: no Out-of-bounds read
        let f = with_event(7, 7, &dests, b"hi/hiku2100");
        assert_eq!(navmap(&f).dest_id, 3);
        // row past the last or negative: inactive
        assert_eq!(navmap(&with_event(8, 7, &dests, b"hi/hiku2100")).active, 0);
        assert_eq!(navmap(&with_event(-1, 7, &dests, b"hi/hiku2100")).active, 0);
        // another event: inactive
        assert_eq!(navmap(&with_event(2, 7, &dests, b"ka/kami0000")).active, 0);
        // destination id out of range: inactive
        assert_eq!(navmap(&with_event(0, 0, &[0], b"hi/hiku2100")).active, 0);
        assert_eq!(navmap(&with_event(0, 0, &[27], b"hi/hiku2100")).active, 0);
    }

    #[test]
    fn navmap_cursor_reads_the_top_menu_without_a_list() {
        // The top menu (List / Input / Search): v16 = 2, v18 not filled yet. navmap() reads it inactive, the
        // cursor read does not.
        let f = with_event(1, 2, &[0, 0, 0], b"hi/hiku2100");
        assert_eq!(navmap(&f).active, 0);
        assert_eq!(navmap_cursor(&f), NavMapCursor { active: 1, row: 1, last_row: 2 });
        assert_eq!(navmap_cursor(&with_event(2, 2, &[], b"hi/hiku2100")).row, 2);
        // On the list it reads the same row as navmap().
        let f = with_event(5, 7, &[26, 16, 1, 2, 19, 20, 22, 3], b"hi/hiku2100");
        assert_eq!(navmap_cursor(&f), NavMapCursor { active: 1, row: 5, last_row: 7 });
        // Another event, a row past the last or negative: inactive.
        assert_eq!(navmap_cursor(&with_event(1, 2, &[], b"ka/kami0000")).active, 0);
        assert_eq!(navmap_cursor(&with_event(3, 2, &[], b"hi/hiku2100")).active, 0);
        assert_eq!(navmap_cursor(&with_event(-1, 2, &[], b"hi/hiku2100")).active, 0);
        // Nothing mapped: inactive.
        assert_eq!(navmap_cursor(&Fake::new()).active, 0);
    }

    #[test]
    fn navmap_list_reads_every_row_in_order() {
        let dests = [26, 16, 1, 2, 19, 20, 22, 3];
        let mut out = [0u8; 64];
        // Wherever the cursor is, the whole list comes back in the list's order.
        for row in [0, 4, 7] {
            out.fill(0);
            let n = navmap_list(&with_event(row, 7, &dests, b"hi/hiku2100"), &mut out);
            assert_eq!(n, 8, "cursor on row {row}");
            assert_eq!(&out[..8], &[26, 16, 1, 2, 19, 20, 22, 3]);
            assert_eq!(out[8], 0, "nothing past the last row");
        }
        // A short save's list: one row.
        assert_eq!(navmap_list(&with_event(0, 0, &[16], b"hi/hiku2100"), &mut out), 1);
        assert_eq!(out[0], 16);
    }

    #[test]
    fn navmap_list_never_hands_out_part_of_a_list() {
        let dests = [26, 16, 1, 2, 19, 20, 22, 3];
        let mut out = [9u8; 8];
        // Not the NavMap, or the cursor read inactive: nothing, and the buffer untouched.
        assert_eq!(navmap_list(&with_event(2, 7, &dests, b"ka/kami0000"), &mut out), 0);
        assert_eq!(navmap_list(&with_event(8, 7, &dests, b"hi/hiku2100"), &mut out), 0);
        assert_eq!(out, [9u8; 8]);
        // A list longer than the buffer: nothing rather than its first rows.
        let mut short = [0u8; 7];
        assert_eq!(navmap_list(&with_event(2, 7, &dests, b"hi/hiku2100"), &mut short), 0);
        assert_eq!(short, [0u8; 7]);
        // One row's id out of 1..=26 (the cursor's row is fine): the list is not trusted.
        let bad = [26, 16, 1, 2, 19, 0, 22, 3];
        assert_eq!(navmap_list(&with_event(2, 7, &bad, b"hi/hiku2100"), &mut out), 0);
        let bad = [26, 16, 1, 2, 19, 20, 22, 27];
        assert_eq!(navmap_list(&with_event(2, 7, &bad, b"hi/hiku2100"), &mut out), 0);
        assert_eq!(out, [9u8; 8]);
    }

    #[test]
    fn navmap_dest_map_matches_the_hiku2100_dispatch() {
        // The constants l257..l336 of worker 9's dispatch (the maps the airship list changes to).
        let pairs = [
            (1, 49), (2, 19), (22, 22), (3, 98), (4, 123), (5, 171), (23, 58), (6, 131), (7, 235), (8, 243),
            (9, 263), (10, 215), (11, 129), (25, 137), (13, 223), (14, 259), (15, 313), (16, 255), (17, 258),
            (18, 208), (19, 21), (20, 21), (21, 92), (24, 254), (26, 392),
        ];
        for (id, map) in pairs {
            assert_eq!(DEST_MAP[id], map, "destination {id}");
            assert!(!region_of_dest(id as i32).is_empty(), "destination {id} has a region");
        }
        assert_eq!(DEST_MAP[12], 0, "destination 12 is never listed, so it has no map");
    }

    #[test]
    fn navmap_regions_follow_the_lists_order() {
        // The ids the NavMap event's script fills its list with, in order; 12 is never listed. Every listed id
        // names a region, and the two the lane crossed keep their own: 6 is Djose Highroad (room 131, ff33's
        // live-read table agrees), 21 the Mushroom Rock password destination.
        let listed = [26u16, 16, 1, 2, 19, 20, 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11, 25, 18, 13, 17, 14, 15];
        for id in listed {
            assert!(!region_of_dest(i32::from(id)).is_empty(), "destination {id} is listed and needs a region");
        }
        assert_eq!(region_of_dest(6), "djose");
        assert_eq!(region_of_dest(21), "mushroom");
        assert_eq!(region_of_dest(26), "besaid");
        assert!(region_of_dest(12).is_empty() && region_of_dest(0).is_empty() && region_of_dest(27).is_empty());
    }

    // A save file as a `Source`: one of the game's own developer saves
    // (`ffx_data/gamedata/ps3data/savesforviewer/N`, a 0x40-byte header and then the `g_SaveData` block), read at
    // its `g_SaveData` addresses.
    struct SaveFile<'a>(&'a [u8]);

    impl Source for SaveFile<'_> {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let Some(at) = addr.checked_sub(SAVE_DATA) else { return false };
            let at = at as usize + 0x40;
            let Some(end) = at.checked_add(out.len()) else { return false };
            let Some(s) = self.0.get(at..end) else { return false };
            out.copy_from_slice(s);
            true
        }
    }

    /// The reader on the game's own developer saves: a structural invariant a group, so that a field read at the
    /// wrong offset or width shows up where a hand-built fake cannot. Shapes only, never a save's values; gated on
    /// the game folder (`tools/native.sh` sets `FFX_GAME_DIR`). Every broken invariant is reported in one message.
    /// The developer saves (the game's own `savesforviewer` 1..=110) are the ground truth: every rule the readers
    /// and the Lua view count on must hold on each. Where a rule fails there, the save is right and the rule was
    /// wrong: the held bit of a celestial weapon can lag its half bit (five saves keep a half-powered Spirit Lance
    /// whose held bit is clear), bit 3 of the optional-aeon byte rides with Yojimbo's, Dark Yojimbo's low bits are
    /// the cavern's own visit state, 0x40 of the cloister byte is the statues-lit flag, and bits 1 and 3 of the
    /// destination word are the story destinations.
    #[test]
    fn every_group_keeps_its_invariants_on_the_developer_saves() {
        let Some(game_dir) = crate::test_support::game_dir("completionist::developer_saves") else {
            eprintln!("developer saves: not read (no game folder; tools/native.sh sets FFX_GAME_DIR)");
            return;
        };
        const KNOWN: u8 = PLY_FLAG_JOIN
            | crate::save_editor::PLY_FLAG_LEFT
            | crate::save_editor::PLY_FLAG_FIX
            | PLY_FLAG_JOINED;
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");
        let (mut saves, mut broken) = (0usize, 0usize);
        let mut held = [0usize; 11];
        let mut report: Vec<String> = Vec::new();
        let mut note = |what: String| {
            broken += 1;
            if report.len() < 60 {
                report.push(what);
            }
        };
        for n in 1..=110u16 {
            let Ok(bytes) = importer.read(&format!("ffx_data/gamedata/ps3data/savesforviewer/{n}")) else { continue };
            let r = read(&SaveFile(&bytes));
            assert_eq!(r.valid, 1, "save {n}: the record is invalid");
            saves += 1;
            // primers: 26 bits, and the game's own count is the mask's population
            if r.primers_mask >> 26 != 0 {
                note(format!("save {n}: primer bits above the 26th: {:#010x}", r.primers_mask));
            }
            let primers = r.primers_mask.count_ones();
            if u32::from(r.primers_count) != primers {
                note(format!("save {n}: primers_count {} but the mask holds {primers} bits", r.primers_count));
            }
            // celestials: seven bits a field, and no weapon is powered past the step before it. Held is read as
            // held | half | full (ff33's rule): the held bit alone may stay clear after the half step.
            for (what, b) in [
                ("held", r.celestial_acquired),
                ("half-powered", r.celestial_half),
                ("fully-powered", r.celestial_full),
            ] {
                if b >> 7 != 0 {
                    note(format!("save {n}: a {what} celestial bit above the seventh: {b:#04x}"));
                }
            }
            let ghost = r.celestial_full & !r.celestial_half;
            if ghost != 0 {
                note(format!("save {n}: fully-powered weapons that are not half-powered: {ghost:#04x}"));
            }
            // optional aeons: three bits (Anima, Yojimbo, the Sisters); nothing above the fourth
            if r.optional_aeons >> 4 != 0 {
                note(format!("save {n}: optional-aeon bits above the fourth: {:#04x}", r.optional_aeons));
            }
            // jecht: nine placed bits and the story tenth make the taken count
            let placed = (r.jecht_flags & 0x01ff).count_ones();
            let tenth = u32::from(r.story >= JECHT_TENTH_STORY);
            if u32::from(r.jecht_taken) != placed + tenth {
                note(format!("save {n}: taken {} but {placed} placed bits and tenth {tenth}", r.jecht_taken));
            }
            // dark aeons: bit 7 of a byte is the win. Dark Yojimbo's low bits are the cavern's own visit state
            // (0x01 before any win), so the other seven carry nothing under bit 7.
            for (i, b) in r.dark_aeons.iter().enumerate() {
                if i != 5 && b & 0x7f != 0 {
                    note(format!("save {n}: dark aeon {i} has bits under the seventh: {b:#04x}"));
                }
            }
            // Penance: a flag, unlocked by the eighth Dark Aeon, and the NavMap's own bit for it
            let dark_done = r.dark_aeons.iter().filter(|b| *b & 0x80 != 0).count();
            if r.penance > 1 {
                note(format!("save {n}: the Penance byte is {}", r.penance));
            }
            if r.penance == 1 && dark_done != 8 {
                note(format!("save {n}: Penance unlocked with {dark_done} of 8 Dark Aeons beaten"));
            }
            if (r.airship_found & 0x0800 != 0) != (r.penance == 1) {
                note(format!(
                    "save {n}: NavMap Penance bit {} but the unlock byte {}",
                    r.airship_found & 0x0800 != 0,
                    r.penance
                ));
            }
            // cloister: six treasures and the statues-lit flag (0x40)
            if r.cloister_chests >> 7 != 0 {
                note(format!("save {n}: cloister bits above the seventh: {:#04x}", r.cloister_chests));
            }
            // destinations: the nine, Penance (bit 11) and the two story destinations (bits 1 and 3)
            let stray = r.airship_found & !0x0fff;
            if stray != 0 {
                note(format!("save {n}: destination bits above the twelfth: {stray:#06x}"));
            }
            // arena: 104 capturable fiends at 0..10, then 35 Arena Creations at 0 or 1
            for (i, c) in r.captures.iter().enumerate() {
                if (i < 104 && *c > 10) || (i >= 104 && *c > 1) {
                    note(format!("save {n}: capture slot {i} holds {c}"));
                }
            }
            // lightning: the best streak never passes the dodged count
            if r.lightning[2] > r.lightning[1] {
                note(format!("save {n}: best streak {} over {} dodged", r.lightning[2], r.lightning[1]));
            }
            // chocobo: a course's clear bit and its kept record agree, except that the Catcher's bit can be set
            // with no record kept (the game sets it before the record write); never a record without the bit
            let record = |course: usize| {
                let k = course * 3;
                u32::from(r.chocobo_records[k]) * 600
                    + u32::from(r.chocobo_records[k + 1]) * 10
                    + u32::from(r.chocobo_records[k + 2])
                    != 0
            };
            for (course, bit) in [1u32, 3, 4, 5].into_iter().enumerate() {
                let cleared = u32::from(r.chocobo_clears) >> bit & 1;
                let kept = u32::from(record(course));
                if (course < 3 && cleared != kept) || (course == 3 && cleared == 0 && kept == 1) {
                    note(format!("save {n}: course {course}: clear bit {cleared}, record kept {kept}"));
                }
            }
            // aeons: the party save's own four flag bits only (in the party, left, fixed, ever joined)
            for f in &r.aeon_flags {
                if *f & !KNOWN != 0 {
                    note(format!("save {n}: aeon flags {f:#04x} outside the party save's four bits"));
                }
            }
            let both = PLY_FLAG_JOIN | PLY_FLAG_JOINED;
            held[r.aeon_flags.iter().filter(|f| **f & both == both).count()] += 1;
        }
        eprintln!("developer saves: {saves} read, {broken} broken invariants; aeons held per save {held:?}");
        assert!(saves >= 100, "read {saves} developer saves");
        assert!(broken == 0, "{broken} broken invariants over {saves} developer saves:\n{}", report.join("\n"));
    }
}
