// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B189 (aeon-preview): what FFXU's Summon list shows beside the aeon
//! under its cursor (the owner, 2026-12-10: "when summoning an aeon, we need
//! to show a status preview for them (HP, MP, overdrive, etc)").
//!
//! Read only while the open battle command list is a summon list (its cells
//! battler indices `8..=17`, Valefor to the Magus sisters: Summon and Yuna's
//! Grand Summon), from the same copy-on-write [`Overlay`] the battle view
//! reads through, so nothing here writes the game's memory:
//!
//! - each aeon's battle actor (`MsGetChr(8..=17)`): `MsSetRamChrData` fills
//!   every one of the 18 characters' actors at the battle's start from its
//!   save record (`ram_party`, `MsSetRamChrParam`), so an aeon not yet
//!   summoned still has its HP and MP (`+0x5d0`, `+0x5d4`), maxima
//!   (`+0x594`, `+0x598`), eight stats (`+0x5a8..`), Overdrive mode, gauge
//!   and full value (`+0x5bb..=+0x5bd`), KO (`+0xdcc`) and field slot;
//! - the commands its status window lists, as `MenuSummon_BuildCommandList`
//!   (`0x008d2b40`) builds them: from `MsMenuStatusNum(0)`'s records
//!   `(chr, group)`, groups 1, 3, 4 and 5 in the first list (group 4 only
//!   its first id, once one is learnt) and group 2 in the second, each the
//!   ids the aeon has (`MsGetSaveCommand`);
//! - the captions the game puts on those two lists and on the stats
//!   (`TOMenuGetStatusMes`, menu text 11: `0x15`, `0x16`, and `7..=14`, the
//!   rows `TkMn2MainStatusPlayerStatus` draws over `ply_save` `+0x2f..`).
//!
//! The game draws no Overdrive mode name for an aeon (`TkMn2DrawOverDrive`
//! only below 8), so neither does the card; the mode byte is still sent.

use ffx_battle::actor::bridge::ms_get_chr;
use ffx_battle::menu::bridge::{STATUS_ROM, ms_menu_get_text};
use ffx_battle::save::bridge::{ms_get_save_command, ms_get_save_ply_join};
use ffx_bridge::Mem;
use ffx_kernel::bridge::excel_data;

use crate::battle::{List, Overlay, Source};

/// The first aeon's battler index (Valefor) and the last (Mindy).
pub const FIRST_AEON: u16 = 8;
pub const LAST_AEON: u16 = 17;
/// The Magus Sisters' combined Summon list entry (`MsGetSaveWindow(..., 5)`
/// pushes `0x30ff` instead of 15, 16, 17 once the sisters are obtained).
pub const MAGUS_SISTERS: u16 = 0x30ff;
pub const FIRST_SISTER: u16 = 15;
pub const LAST_SISTER: u16 = 17;
/// At most this many ids in each of an aeon's two command lists.
pub const MAX_COMMANDS: usize = 32;
/// The labels sent: the eight stats, then the two command lists' captions.
pub const LABELS: usize = 10;
/// `STATUS_ROM` records read at most (its list ends at an `0xff` byte).
const MAX_RECORDS: usize = 1024;
/// A caption's bytes at most.
const MAX_LABEL: usize = 64;

const SAVE_MENU: u32 = 0x0113_079c;
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const CHR_SIZE: u32 = 0x880;

pub const MAGIC: u32 = u32::from_le_bytes(*b"FXAE");
pub const VERSION: u16 = 1;
const HEADER: usize = 16;
const RECORD: usize = 40;

/// One aeon of the open summon list.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Aeon {
    /// The battler index (8 Valefor .. 17 Mindy).
    pub index: u8,
    /// Bit 0 joined (`ply_save +0x2c` bit 0), 1 KO (`+0xdcc`), 2 in the
    /// battle now (`+0xdc8`).
    pub flags: u8,
    /// Overdrive mode, gauge and full value (`+0x5bb`, `+0x5bc`, `+0x5bd`).
    pub mode: u8,
    pub gauge: u8,
    pub gauge_max: u8,
    pub hp: i32,
    pub max_hp: i32,
    pub mp: i32,
    pub max_mp: i32,
    /// Strength, defence, magic, magic defence, agility, luck, evasion,
    /// accuracy (`+0x5a8..+0x5af`).
    pub stats: [u8; 8],
    /// Its field character slot in `g_ChrArray` (`-1` none: not summoned).
    pub slot: i16,
    /// Its model id (`+8`, `MsGetChrID`'s): kind in the top 4 bits.
    pub model: u16,
    /// Its status window's two command lists.
    pub commands: Vec<u16>,
    pub overdrives: Vec<u16>,
}

/// The aeons of the open summon list and the game's captions.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Preview {
    pub aeons: Vec<Aeon>,
    /// Stat captions 0..8, then the two lists' (raw game text, no codes).
    pub labels: Vec<Vec<u8>>,
}

/// The aeons a list's cells name, in the list's order: `None` unless every
/// used cell is an aeon's battler index (`8..=17`) or the Magus Sisters'
/// combined entry (`0x30ff`, expanded to `15..=17`).
#[must_use]
pub fn summon_cells(list: &List) -> Option<Vec<u16>> {
    let mut out = Vec::new();
    for c in &list.cells {
        if c.id == 0xff {
            continue;
        }
        if c.id == MAGUS_SISTERS {
            for sister in FIRST_SISTER..=LAST_SISTER {
                if !out.contains(&sister) {
                    out.push(sister);
                }
            }
            continue;
        }
        if !(FIRST_AEON..=LAST_AEON).contains(&c.id) {
            return None;
        }
        if !out.contains(&c.id) {
            out.push(c.id);
        }
    }
    (!out.is_empty()).then_some(out)
}

/// Per-battle cache of `STATUS_ROM` aeon command records (static ROM data).
/// Avoids rescanning up to `MAX_RECORDS` entries on every battle update while
/// a Summon list is open; cleared automatically between battles with `Overkills`.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Cache {
    rom: u32,
    list: u32,
    records: Vec<(u8, u8, u16)>,
}

/// `MsMenuStatusNum(0)`'s aeon records `(a, b, id)` until the `0xff` one, cached
/// per `(STATUS_ROM, list)` pointer pair.
pub(crate) fn records_cached<'a, M: Mem>(mem: &M, cache: &'a mut Cache) -> &'a [(u8, u8, u16)] {
    let rom = STATUS_ROM.get(mem);
    if rom == 0 {
        cache.rom = 0;
        cache.list = 0;
        cache.records.clear();
        return &[];
    }
    let (list, _) = excel_data(mem, 0, rom);
    if list == 0 {
        cache.rom = 0;
        cache.list = 0;
        cache.records.clear();
        return &[];
    }
    if cache.rom != rom || cache.list != list {
        cache.records.clear();
        for i in 0..MAX_RECORDS {
            #[allow(clippy::cast_possible_truncation)] // below MAX_RECORDS
            let at = list.wrapping_add(4 * i as u32);
            let a = mem.read::<u8>(at);
            if a == 0xff {
                break;
            }
            if (FIRST_AEON..=LAST_AEON).contains(&u16::from(a)) {
                cache.records.push((
                    a,
                    mem.read::<u8>(at.wrapping_add(1)),
                    mem.read::<u16>(at.wrapping_add(2)),
                ));
            }
        }
        cache.rom = rom;
        cache.list = list;
    }
    &cache.records
}

/// `TkMenuGetCommandOffset`/`Max` of `(chr, group)`: the run the menus read,
/// from the first matching record for as many as match.
fn group(records: &[(u8, u8, u16)], chr: u8, group: u8) -> &[(u8, u8, u16)] {
    let n = records.iter().filter(|r| r.0 == chr && r.1 == group).count();
    let first = records.iter().position(|r| r.0 == chr && r.1 == group).unwrap_or(0);
    records.get(first..first + n).unwrap_or(&[])
}

/// `MenuSummon_BuildCommandList(chr)`'s two lists.
pub(crate) fn command_lists<M: Mem>(mem: &mut M, records: &[(u8, u8, u16)], chr: u8) -> (Vec<u16>, Vec<u16>) {
    let (mut first, mut second) = (Vec::new(), Vec::new());
    for g in [1u8, 3, 4, 5, 2] {
        let run = group(records, chr, g);
        let out = if g == 2 { &mut second } else { &mut first };
        for &(_, _, id) in run {
            if ms_get_save_command(mem, i32::from(chr), u32::from(id)) == 0 {
                continue;
            }
            if out.len() < MAX_COMMANDS {
                // group 4 stands for its first entry, whichever is learnt
                out.push(if g == 4 { run[0].2 } else { id });
            }
            if g == 4 {
                break;
            }
        }
    }
    (first, second)
}

/// A field character slot from an actor's character pointer (`-1` none).
fn slot<M: Mem>(mem: &M, actor: u32) -> i16 {
    let chars: u32 = mem.read(CHR_ARRAY);
    let count = mem.read::<i32>(CHR_COUNT).clamp(0, 256).cast_unsigned();
    let chara: u32 = mem.read(actor);
    if chars == 0 || chara < chars || !(chara - chars).is_multiple_of(CHR_SIZE) {
        return -1;
    }
    let n = (chara - chars) / CHR_SIZE;
    if n < count { i16::try_from(n).unwrap_or(-1) } else { -1 }
}

/// Menu text 11's line `id` without its codes (`TOMenuGetStatusMes`).
fn label<S: Source>(mem: &Overlay<'_, S>, id: u32, kana: u32) -> Vec<u8> {
    let mut t = crate::status_overdrive::plain_text(mem, ms_menu_get_text(mem, 11, id, kana));
    t.truncate(MAX_LABEL);
    t
}

/// The preview of the aeons `cells` names (the open summon list's), caching
/// `STATUS_ROM` records across updates of the same battle in `cache`.
pub fn read_cached<S: Source>(mem: &mut Overlay<'_, S>, cells: &[u16], cache: &mut Cache) -> Preview {
    let recs = records_cached(mem, cache);
    let mut aeons = Vec::with_capacity(cells.len());
    for &index in cells {
        let i = u32::from(index);
        let a = ms_get_chr(mem, i);
        let b = |o: u32| mem.read::<u8>(a.wrapping_add(o));
        let mut stats = [0u8; 8];
        for (k, s) in (0u32..).zip(stats.iter_mut()) {
            *s = b(0x5a8 + k);
        }
        let flags = u8::from(ms_get_save_ply_join(mem, i) != 0)
            | u8::from(b(0xdcc) != 0) << 1
            | u8::from(b(0xdc8) != 0) << 2;
        let (mode, gauge, gauge_max) = (b(0x5bb), b(0x5bc), b(0x5bd));
        let read_i32 = |o: u32| mem.read::<i32>(a.wrapping_add(o));
        let (hp, max_hp, mp, max_mp) = (read_i32(0x5d0), read_i32(0x594), read_i32(0x5d4), read_i32(0x598));
        let model = u16::try_from(mem.read::<u32>(a.wrapping_add(8)) & 0xffff).unwrap_or(0);
        let slot = slot(mem, a);
        #[allow(clippy::cast_possible_truncation)] // FIRST_AEON..=LAST_AEON
        let (commands, overdrives) = command_lists(mem, recs, index as u8);
        aeons.push(Aeon {
            #[allow(clippy::cast_possible_truncation)]
            index: index as u8,
            flags,
            mode,
            gauge,
            gauge_max,
            hp,
            max_hp,
            mp,
            max_mp,
            stats,
            slot,
            model,
            commands,
            overdrives,
        });
    }
    let kana = (mem.read::<u32>(SAVE_MENU) >> 3) & 1;
    let mut labels: Vec<Vec<u8>> = (7..=14).map(|id| label(mem, id, kana)).collect();
    labels.push(label(mem, 0x15, kana));
    labels.push(label(mem, 0x16, kana));
    Preview { aeons, labels }
}

/// The preview of the aeons `cells` names (the open summon list's).
#[cfg(test)]
pub fn read<S: Source>(mem: &mut Overlay<'_, S>, cells: &[u16]) -> Preview {
    read_cached(mem, cells, &mut Cache::default())
}

/// Encodes "FXAE" into `out`, reusing its capacity across calls (zero allocation after warm-up).
pub fn encode_into(out: &mut Vec<u8>, update: u32, p: Option<&Preview>) {
    out.clear();
    out.extend_from_slice(&MAGIC.to_le_bytes());
    out.extend_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)]
    out.extend_from_slice(&(RECORD as u16).to_le_bytes());
    out.extend_from_slice(&update.to_le_bytes());
    let Some(p) = p else {
        out.extend_from_slice(&[0, 0, 0, 0]);
        return;
    };
    let aeons = &p.aeons[..p.aeons.len().min(usize::from(LAST_AEON - FIRST_AEON + 1))];
    #[allow(clippy::cast_possible_truncation)] // at most 10 each
    out.extend_from_slice(&[aeons.len() as u8, p.labels.len().min(LABELS) as u8, 0, 0]);
    debug_assert_eq!(out.len(), HEADER);
    for l in p.labels.iter().take(LABELS) {
        let l = &l[..l.len().min(MAX_LABEL)];
        #[allow(clippy::cast_possible_truncation)] // at most MAX_LABEL
        out.push(l.len() as u8);
        out.extend_from_slice(l);
    }
    for a in aeons {
        let c = &a.commands[..a.commands.len().min(MAX_COMMANDS)];
        let o = &a.overdrives[..a.overdrives.len().min(MAX_COMMANDS)];
        let start = out.len();
        #[allow(clippy::cast_possible_truncation)] // at most MAX_COMMANDS
        out.extend_from_slice(&[a.index, a.flags, a.mode, a.gauge, a.gauge_max, c.len() as u8, o.len() as u8, 0]);
        for v in [a.hp, a.max_hp, a.mp, a.max_mp] {
            out.extend_from_slice(&v.to_le_bytes());
        }
        out.extend_from_slice(&a.stats);
        out.extend_from_slice(&a.slot.to_le_bytes());
        out.extend_from_slice(&a.model.to_le_bytes());
        out.extend_from_slice(&[0; 4]);
        debug_assert_eq!(out.len() - start, RECORD);
        for id in c.iter().chain(o) {
            out.extend_from_slice(&id.to_le_bytes());
        }
    }
}

/// The "FXAE" bytes `ffxu_battle_aeons` hands out (`native/include/ffx_unity_battle.h`).
#[cfg(test)]
#[must_use]
pub fn encode(update: u32, p: Option<&Preview>) -> Vec<u8> {
    let mut out = Vec::with_capacity(512);
    encode_into(&mut out, update, p);
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::battle::Cell;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, b) in (0u32..).zip(out.iter_mut()) {
                *b = m.get(&addr.wrapping_add(i)).copied().unwrap_or(0);
            }
            true
        }
    }

    const TOP: u32 = 0x1000_0000;
    const SIZE: u32 = 0xf90;
    const ROM: u32 = 0x3000_0000;
    const PLY: u32 = 0x0113_205c;

    fn cells(ids: &[u16]) -> List {
        List {
            cells: ids.iter().map(|&id| Cell { id, usable: 0, value: None, overdrive: false, gear: 0 }).collect(),
            ..List::default()
        }
    }

    /// Valefor (8) joined, with stats, an Overdrive gauge and two learnt
    /// commands of three; Ifrit (9) KO.
    fn game() -> Fake {
        let m = Fake::default();
        m.put(0x0113_34d4, &TOP.to_le_bytes());
        for (i, hp, mp, gauge) in [(8u32, 1234i32, 56i32, 40u8), (9, 0, 20, 0)] {
            let a = TOP + i * SIZE;
            m.put(a + 0x5d0, &hp.to_le_bytes());
            m.put(a + 0x594, &1500i32.to_le_bytes());
            m.put(a + 0x5d4, &mp.to_le_bytes());
            m.put(a + 0x598, &60i32.to_le_bytes());
            m.put(a + 0x5a8, &[10, 11, 12, 13, 14, 15, 16, 17]);
            m.put(a + 0x5bb, &[2, gauge, 100]);
            m.put(a + 8, &(0x0010 + i).to_le_bytes());
            m.put(PLY + i * 0x94 + 0x2c, &[1]);
        }
        m.put(TOP + 9 * SIZE + 0xdcc, &[2]);
        // STATUS_ROM: one segment of records from ROM + 0x20
        m.put(0x0112_a958, &ROM.to_le_bytes());
        m.put(ROM, &1u16.to_le_bytes());
        m.put(ROM + 8, &[0, 0, 0, 0, 4, 0, 0, 0, 0x20, 0, 0, 0]);
        let recs: [(u8, u8, u16); 6] = [
            (8, 1, 0x3001), // learnt
            (8, 1, 0x3002), // not
            (8, 2, 0x3003), // learnt overdrive
            (8, 4, 0x3004), // group 4: stands for its first
            (8, 4, 0x3005), // learnt
            (9, 1, 0x3001),
        ];
        for (k, (a, b, id)) in (0u32..).zip(recs) {
            let [lo, hi] = id.to_le_bytes();
            m.put(ROM + 0x20 + 4 * k, &[a, b, lo, hi]);
        }
        m.put(ROM + 0x20 + 4 * 6, &[0xff]);
        // Valefor's command words (ply_save +0x3e): bits 1, 3, 5
        m.put(PLY + 8 * 0x94 + 0x3e, &0b10_1010u16.to_le_bytes());
        m
    }

    #[test]
    fn only_a_summon_list_is_read() {
        assert_eq!(summon_cells(&cells(&[8, 0xff, 9])), Some(vec![8, 9]));
        assert_eq!(
            summon_cells(&cells(&[8, 9, MAGUS_SISTERS])),
            Some(vec![8, 9, 15, 16, 17]),
            "Magus Sisters entry 0x30ff expands to Cindy, Sandy and Mindy",
        );
        assert_eq!(summon_cells(&cells(&[MAGUS_SISTERS, 0x3001])), None, "a mixed command list");
        assert_eq!(summon_cells(&cells(&[8, 0x3001])), None, "a command list");
        assert_eq!(summon_cells(&cells(&[0, 1])), None, "the party");
        assert_eq!(summon_cells(&cells(&[0xff])), None);
        assert_eq!(summon_cells(&cells(&[18])), None);
    }

    #[test]
    fn aeons_carry_the_games_values_and_leave_its_memory_alone() {
        let m = game();
        let before = m.0.borrow().clone();
        let p = read(&mut Overlay::new(&m), &[8, 9]);
        assert_eq!(p.aeons.len(), 2);
        let v = &p.aeons[0];
        assert_eq!((v.index, v.flags, v.hp, v.max_hp, v.mp, v.max_mp), (8, 1, 1234, 1500, 56, 60));
        assert_eq!((v.mode, v.gauge, v.gauge_max), (2, 40, 100));
        assert_eq!(v.stats, [10, 11, 12, 13, 14, 15, 16, 17]);
        assert_eq!(v.model, 0x18);
        assert_eq!(v.slot, -1, "not summoned: no field character");
        assert_eq!(v.commands, [0x3001, 0x3004], "group 1's learnt, group 4 as its first");
        assert_eq!(v.overdrives, [0x3003]);
        let k = &p.aeons[1];
        assert_eq!((k.index, k.flags & 2, k.hp), (9, 2, 0), "KO");
        assert!(k.commands.is_empty());
        assert_eq!(p.labels.len(), LABELS);
        assert_eq!(*m.0.borrow(), before, "the reader wrote into the game");
    }

    #[test]
    fn encoding_has_the_documented_layout() {
        let p = read(&mut Overlay::new(&game()), &[8]);
        let b = encode(7, Some(&p));
        assert_eq!(&b[0..4], b"FXAE");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(usize::from(u16::from_le_bytes([b[6], b[7]])), RECORD);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 7);
        assert_eq!((b[12], b[13]), (1, LABELS as u8));
        // ten empty labels, then the record
        let r = HEADER + LABELS;
        assert_eq!(&b[r..r + 8], &[8, 1, 2, 40, 100, 2, 1, 0]);
        assert_eq!(i32::from_le_bytes(b[r + 8..r + 12].try_into().unwrap()), 1234);
        assert_eq!(&b[r + 24..r + 32], &[10, 11, 12, 13, 14, 15, 16, 17]);
        assert_eq!(i16::from_le_bytes([b[r + 32], b[r + 33]]), -1);
        let ids: Vec<u16> =
            b[r + RECORD..].chunks(2).map(|c| u16::from_le_bytes([c[0], c[1]])).collect();
        assert_eq!(ids, [0x3001, 0x3004, 0x3003]);
        assert_eq!(b.len(), r + RECORD + 6);
        let none = encode(3, None);
        assert_eq!(none.len(), HEADER);
        assert_eq!(none[12], 0);
    }

    #[test]
    fn a_long_status_list_is_bounded() {
        let m = game();
        // no end byte within the cap: the reader stops at MAX_RECORDS
        for k in 6u32..(MAX_RECORDS as u32 + 10) {
            m.put(ROM + 0x20 + 4 * k, &[8, 1, 0x01, 0x30]);
        }
        let p = read(&mut Overlay::new(&m), &[8]);
        assert!(p.aeons[0].commands.len() <= MAX_COMMANDS);
        let b = encode(0, Some(&p));
        assert!(b.len() < 4096);
    }

    #[test]
    fn status_rom_cache_reuses_records_and_encode_into_reuses_capacity() {
        let m = game();
        let mut cache = Cache::default();
        let first = read_cached(&mut Overlay::new(&m), &[8], &mut cache);
        assert_eq!(first.aeons[0].commands, [0x3001, 0x3004]);
        // Overwrite the ROM list bytes at the same pointer: a cached read must not rescan them
        m.put(ROM + 0x20, &[0xff]);
        let second = read_cached(&mut Overlay::new(&m), &[8], &mut cache);
        assert_eq!(second.aeons[0].commands, [0x3001, 0x3004]);
        // encode_into reuses buffer capacity without reallocating after warm-up
        let mut buf = Vec::with_capacity(512);
        encode_into(&mut buf, 1, Some(&first));
        let ptr = buf.as_ptr();
        let cap = buf.capacity();
        encode_into(&mut buf, 2, Some(&second));
        assert_eq!(buf.as_ptr(), ptr);
        assert_eq!(buf.capacity(), cap);
        assert_eq!(u32::from_le_bytes([buf[8], buf[9], buf[10], buf[11]]), 2);
    }
}
