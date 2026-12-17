// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B484, save-editor-2): the party's and the aeons' attributes of the save editor.

//! Slice 2 of the save editor (lane B484): a section of [`super`], on the same queue, gate and C ABI as slice 1.
//!
//! The rules are the game's own. A party member's maximum HP and MP and its eight stats are its save bonus
//! (`ply_save +0x04`, `+0x08`, `+0x0c`-`+0x13`) on top of the sphere grid; an aeon's are Yuna's by its `ply_rom`
//! record, raised by the battles fought, on top of its own bonus ([`natural`]). `MsSetSaveParam` then adds the
//! worn gear's percentages and auto-abilities and clamps: 9,999 HP and 999 MP (99,999 and 9,999 with Break HP
//! Limit and Break MP Limit), stats 255, and the current HP and MP never above the maximums. So the editor writes
//! the bonus that makes the value *before gear* what was asked, and lets the game work out the rest. A party
//! member's record holding values the game would not work out keeps them: the edit moves the one it names by what
//! the game moved it, and no other value changes. The game itself writes no such record (`MsSetSaveParamAll` runs
//! at the end of the menus' load path, `MsSetSaveParam` at every node of the grid and at a change of gear). One is
//! read when the sphere grid's totals are missing from `g_BtlAbilityMap`: every value before gear then reads as the
//! record's own bonus alone. The developers' boot loader leaves them so (`TkDebugLoadViewerSave` copies the save
//! block and jumps; the menus' path that rebuilds the totals does not run), so a developer save used to read that
//! way at boot until its first in-game load; since lane B490 (`crate::devboot`) that rebuild runs the frame the save
//! is copied in, and the record is the game's own from the start. Read all the same, such a record behaves as
//! before: an in-game load runs that path, after which the record is the game's own and an edit made before it
//! keeps its value, the bonus being what was written.
//! An aeon's record is the game's afterwards: its values are Yuna's, which the game works out again at every
//! battle's end.
//!
//! - **Stats** ([`apply_set_stat`]): HP and MP are the current values. The maximums and the eight stats set the
//!   bonus, then `MsSetSaveParam`. Refused: above the game's maximum for what is worn, below what the sphere grid
//!   (an aeon: Yuna's stats) already gives, and HP `0`.
//! - **AP and S.Lv** ([`apply_set_ap`], [`apply_set_slv`]): raising AP goes through `MsSaveAddAP`, which also levels
//!   up, so an AP that would reach the next S.Lv is refused ("set the S.Lv instead"); lowering writes the AP. An
//!   S.Lv is `0..=99`, and the AP must not already pay for the level after the new one.
//! - **Kills** ([`apply_set_kills`]): `ply_save +0x54`.
//! - **Overdrive modes** ([`apply_set_overdrive_mode`], [`apply_set_overdrive_current`]): the mode bits `+0x88` with
//!   their counters `+0x60`, as the game learns them. A forgotten mode's counter goes back to its full need, or the
//!   game would teach it again at the next event. The mode in use, the last one learned and the one the character
//!   starts with stay.
//! - **Learned abilities** ([`apply_set_learned`]): the game's own lists (`st_number.bin`: the Abilities page's four
//!   for the party, the Aeons page's four for aeons) through `MsSetSaveCommand`. Cannot be forgotten: one the
//!   character starts with, an Overdrive, one the sphere grid teaches (it would come back), and the last one learned
//!   in its tab.
//!
//! A character who has not joined (an aeon not yet obtained) and Seymour's guest record are left alone. Ability
//! and Overdrive mode names are the game's text: the host resolves them; nothing here names them.

use ffx_battle::menu::bridge::{ms_get_next_ap, ms_menu_get_text, ms_menu_status_num};
use ffx_battle::save_param::bridge::{SUM_ASSURE, chr_ability_map};
use ffx_bridge::Mem;
use ffx_kernel::bridge::{excel_data, ms_check_range};
use serde_json::{Map, Value, json};

use super::{
    AEON_FIRST, AEON_NAMES, PARTY_MEMBERS, PARTY_NAMES, PLY_FLAG_JOIN, PLY_FLAGS, SaveBackend,
    SaveEdit, game_loaded, ply, read_u32,
};
use crate::ability_curator::{
    self as curator, ListRef, PAGE_KINDS, REFUSE_LAST_IN_TAB, REFUSE_NO_START_DATA,
    REFUSE_OVERDRIVE, REFUSE_STARTING, StatusEntry,
};
use crate::battle::{Overlay, Source};

// ---- Addresses, limits and names -------------------------------------------------------------------------------

/// `MsSetSaveParam(chr)` (`0x007860f0`), called on the game thread.
pub const MS_SET_SAVE_PARAM: u32 = 0x0078_60f0;
/// `MsGetNextAP(chr)` (`0x00784e90`), called on the game thread.
pub const MS_GET_NEXT_AP: u32 = 0x0078_4e90;

/// The game's maximum for a stat (`MsSetSaveParam`'s clamp).
pub const STAT_MAX: u32 = 255;
/// Maximum HP without and with Break HP Limit (`ply_save +0x4c` bit 9).
pub const HP_MAX: u32 = 9_999;
pub const HP_MAX_BREAK: u32 = 99_999;
/// Maximum MP without and with Break MP Limit (`ply_save +0x4c` bit 10).
pub const MP_MAX: u32 = 999;
pub const MP_MAX_BREAK: u32 = 9_999;
/// `MsSaveAddAP`'s own ceiling for a character's AP.
pub const AP_MAX: u32 = 999_999_999;
/// The most S.Lv a character has (`ply_save +0x3b`).
pub const SLV_MAX: u8 = 99;
/// The kill counter is a `u32`; the editor stops at the game's ceiling for its other counters.
pub const KILLS_MAX: u32 = 99_999_999;
/// Overdrive modes `0..=16` (the bits of `ply_save +0x88` and the counters of `+0x60`).
pub const MODE_COUNT: u8 = 17;

/// Seymour's guest record: never edited.
const SEYMOUR: u8 = 7;
const BREAK_HP_LIMIT: u16 = 1 << 9;
const BREAK_MP_LIMIT: u16 = 1 << 10;
/// `g_SaveMenu`: bit 3 asks for kana names (`MsMenuGetText`'s `second`), as the status page reads it.
const SAVE_MENU: u32 = 0x0113_079c;
/// The menu text id of Overdrive mode 0's name: `MsMenuGetText(1, 0x1033 + mode, kana)`.
const MODE_TEXT: u32 = 0x1033;

/// The `ply_save` record fields this slice reads and writes.
const BONUS_HP: u32 = 0x04; // u32
const BONUS_MP: u32 = 0x08; // u32
const BONUS_STAT: u32 = 0x0c; // 8 × u8
const TOTAL_AP: u32 = 0x14; // u32
const AP: u32 = 0x18; // u32
const HP: u32 = 0x1c; // u32, current
const MP: u32 = 0x20; // u32, current
const MAX_HP: u32 = 0x24; // u32
const MAX_MP: u32 = 0x28; // u32
const STAT: u32 = 0x2f; // 8 × u8, with gear
const MODE: u32 = 0x38; // u8, the Overdrive mode in use
const SLV: u32 = 0x3b; // u8
const SLV_SPENT: u32 = 0x3c; // u8
const AP_FLAGS: u32 = 0x4c; // u16, the auto-ability bits
const KILLS: u32 = 0x54; // u32
const LIMIT_COUNT: u32 = 0x60; // 20 × u16, the Overdrive counters
const LIMIT_OBTAINED: u32 = 0x88; // u32, the Overdrive modes obtained

/// The eight stats in the record's order (`ply_save +0x2f`), by the status pages' names.
pub const STAT_NAMES: [&str; 8] = [
    "strength",
    "defense",
    "magic",
    "magic_defense",
    "agility",
    "luck",
    "evasion",
    "accuracy",
];
const STAT_LABELS: [&str; 8] = [
    "Strength",
    "Defense",
    "Magic",
    "Magic Defense",
    "Agility",
    "Luck",
    "Evasion",
    "Accuracy",
];

/// The Aeons page's four lists (`st_number.bin` kinds, sub 0): skills, special, black magic, white magic, as the
/// party's [`PAGE_KINDS`] are the Abilities page's.
const AEON_KINDS: [u8; 4] = [0x42, 0x43, 0x46, 0x47];
const TAB_NAMES: [&str; 4] = ["skill", "special", "black", "white"];
/// The status record that ends the command lists (`TkMenuGetCommandOffset`).
const STATUS_END: u8 = 0xff;
const MAX_STATUS_RECORDS: u32 = 0x200;

/// Why an ability the character's sphere grid teaches cannot be forgotten.
pub const REFUSE_GRID: &str = "the sphere grid teaches it: it would come back after a load";
/// Why Seymour's record is never edited.
pub const REFUSE_SEYMOUR: &str = "slot 7 is Seymour's guest record";
/// Why the kernel's Overdrive counters could not be read.
pub const REFUSE_NO_OVERDRIVE_DATA: &str = "the game's Overdrive data could not be read";

/// A value of the Attributes page: the current HP and MP, their maximums, and the eight stats.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Stat {
    Hp,
    Mp,
    MaxHp,
    MaxMp,
    Strength,
    Defense,
    Magic,
    MagicDefense,
    Agility,
    Luck,
    Evasion,
    Accuracy,
}

/// The twelve values with their JSON keys and labels.
const STATS: [(Stat, &str, &str); 12] = [
    (Stat::Hp, "hp", "HP"),
    (Stat::Mp, "mp", "MP"),
    (Stat::MaxHp, "max_hp", "max HP"),
    (Stat::MaxMp, "max_mp", "max MP"),
    (Stat::Strength, "strength", STAT_LABELS[0]),
    (Stat::Defense, "defense", STAT_LABELS[1]),
    (Stat::Magic, "magic", STAT_LABELS[2]),
    (Stat::MagicDefense, "magic_defense", STAT_LABELS[3]),
    (Stat::Agility, "agility", STAT_LABELS[4]),
    (Stat::Luck, "luck", STAT_LABELS[5]),
    (Stat::Evasion, "evasion", STAT_LABELS[6]),
    (Stat::Accuracy, "accuracy", STAT_LABELS[7]),
];

impl Stat {
    /// The value whose JSON key is `key`.
    pub fn parse(key: &str) -> Option<Stat> {
        STATS.iter().find(|(_, k, _)| *k == key).map(|(s, _, _)| *s)
    }

    /// The JSON key.
    pub fn key(self) -> &'static str {
        STATS
            .iter()
            .find(|(s, _, _)| *s == self)
            .map_or("", |(_, k, _)| *k)
    }

    fn label(self) -> &'static str {
        STATS
            .iter()
            .find(|(s, _, _)| *s == self)
            .map_or("", |(_, _, l)| *l)
    }

    /// The value's place among the ten with a bonus: the eight stats (`0..8`), then HP (`8`) and MP (`9`); `None`
    /// for the current HP and MP.
    fn slot(self) -> Option<usize> {
        match self {
            Stat::Hp | Stat::Mp => None,
            Stat::MaxHp => Some(8),
            Stat::MaxMp => Some(9),
            stat => Some(usize::from(stat as u8) - 4),
        }
    }

        /// The least the game holds (`MsSetSaveParam`): every stat but Evasion is `1` at least.
    pub fn floor(self) -> u32 {
        match self {
            Stat::Evasion | Stat::Hp | Stat::Mp | Stat::MaxHp | Stat::MaxMp => 0,
            _ => 1,
        }
    }

    /// The least the game holds of each stat, in [`STAT_NAMES`] order.
    pub const FLOORS: [i32; 8] = [1, 1, 1, 1, 1, 1, 0, 1];

    /// The most the value can be with the auto-ability bits `flags` (`ply_save +0x4c`).
    pub fn limit(self, flags: u16) -> u32 {
        match self {
            Stat::MaxHp if flags & BREAK_HP_LIMIT != 0 => HP_MAX_BREAK,
            Stat::MaxHp => HP_MAX,
            Stat::MaxMp if flags & BREAK_MP_LIMIT != 0 => MP_MAX_BREAK,
            Stat::MaxMp => MP_MAX,
            _ => STAT_MAX,
        }
    }
}

/// `9,999`: a number as the toasts show it.
fn comma(n: u32) -> String {
    let digits = n.to_string();
    let mut out = String::with_capacity(digits.len() + digits.len() / 3);
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            out.push(',');
        }
        out.push(c);
    }
    out
}

fn name_of(chr: u8) -> &'static str {
    if chr < PARTY_MEMBERS {
        PARTY_NAMES[usize::from(chr)]
    } else if chr == SEYMOUR {
        "Seymour"
    } else {
        AEON_NAMES[usize::from(chr - AEON_FIRST)]
    }
}

// ---- The game's arithmetic ---------------------------------------------------------------------------------------

/// Character `chr`'s ten values before its own bonus and gear: the eight stats, then HP and MP. A party member's
/// are its save values plus the sphere grid (`chr_ability_map`); an aeon's come from Yuna's.
pub fn natural(mem: &impl Mem, chr: u8) -> [i32; 10] {
    if chr < AEON_FIRST {
        chr_ability_map(mem, u32::from(chr)).0
    } else {
        aeon_natural(mem, u32::from(chr))
    }
}

/// `MsSetSaveParam`'s aeon part (`aeon_stats` in ffx-rust, private there): an aeon's ten values before its own
/// bonus, from Yuna's (character 1) HP, MP and stats by its `ply_rom` record, raised to the floors for the battles
/// fought (`sum_assure`, one step every 30 up to 20).
fn aeon_natural(mem: &impl Mem, i: u32) -> [i32; 10] {
    let rom = ffx_battle::menu::bridge::PLY_ROM.get(mem);
    let (rec, _) = excel_data(mem, i.cast_signed(), rom);
    let (y, _) = chr_ability_map(mem, 1);
    let hp = ms_check_range(y[8], 0, 9999);
    let mp = ms_check_range(y[9], 0, 999);
    let st: [i32; 8] = std::array::from_fn(|k| ms_check_range(y[k], i32::from(k != 6), 0xff));
    let byte = |o: u32| i32::from(mem.read::<u8>(rec.wrapping_add(o)));
    let t = (hp / 100)
        .wrapping_add(st[7])
        .wrapping_add(mp / 10)
        .wrapping_add(st[6])
        .wrapping_add(st[4])
        .wrapping_add(st[3])
        .wrapping_add(st[2])
        .wrapping_add(st[1])
        .wrapping_add(st[0]);
    // a zero divisor faults in the original; never in the game's data
    let div = |t: i32, d: i32| if d == 0 { 0 } else { t.wrapping_div(d) };
    let mut hpn = byte(0x19)
        .wrapping_mul(hp)
        .wrapping_div(100)
        .wrapping_add(byte(0x18).wrapping_mul(t));
    let mut mpn = byte(0x1b)
        .wrapping_mul(mp)
        .wrapping_div(100)
        .wrapping_add(byte(0x1a).wrapping_mul(t).wrapping_div(10));
    // the stats but luck, which is Yuna's
    let mut a = [0i32; 8];
    for (k, o) in [
        (0, 0x1c),
        (1, 0x1e),
        (2, 0x20),
        (3, 0x22),
        (4, 0x24),
        (6, 0x26),
        (7, 0x28),
    ] {
        a[k] = div(t, byte(o)).wrapping_add(byte(o + 1).wrapping_mul(st[k]).wrapping_div(10));
    }
    a[5] = st[5];
    let steps = ffx_battle::save::bridge::BATTLE_COUNT.get(mem) / 0x1e;
    if steps >= 1 {
        let steps = i32::try_from(steps.min(0x14)).unwrap_or(i32::MAX);
        let id = i.cast_signed() + (steps * 5 - 9) * 2;
        let (q, _) = excel_data(mem, id, SUM_ASSURE.get(mem));
        hpn = hpn.max(i32::from(mem.read::<u16>(q)));
        mpn = mpn.max(i32::from(mem.read::<u16>(q.wrapping_add(2))));
        for (k, o) in [(0, 4), (1, 5), (2, 6), (3, 7), (7, 8), (6, 9), (4, 0xa)] {
            a[k] = a[k].max(i32::from(mem.read::<u8>(q.wrapping_add(o))));
        }
    }
    let mut v = [0i32; 10];
    v[..8].copy_from_slice(&a);
    v[8] = hpn;
    v[9] = mpn;
    v
}

/// The `command.bin` record of `cmd` (`0` when the table has none), as `MsGetExcelData` finds it.
pub(super) fn excel_command(mem: &impl Mem, cmd: u16) -> u32 {
    let table: u32 = mem.read(crate::abilities::COMMAND_TABLE);
    if table == 0 {
        return 0;
    }
    excel_data(mem, i32::from(cmd & 0xfff), table).0
}

// ---- Reads -------------------------------------------------------------------------------------------------------

/// What the rules need from game memory: the same through a read-only [`Source`] and a [`SaveBackend`].
trait Peek {
    fn p8(&mut self, addr: u32) -> u8;
    /// `MsMenuStatusNum(0, 0)`: the first `st_number.bin` record.
    fn status_records(&mut self) -> u32;
    /// The `command.bin` record of `cmd` (`0` when the table has none).
    fn command_record(&mut self, cmd: u16) -> u32;
    /// [`natural`].
    fn natural(&mut self, chr: u8) -> Result<[i32; 10], String>;
    /// `MsGetNextAP(chr)`.
    fn next_ap(&mut self, chr: u8) -> Result<i32, String>;
    /// The learned-command words character `chr` starts a new game with (kernel `ply_save.bin` `+0x3e`), or `None`
    /// when the game's data cannot be read.
    fn starting(&mut self, chr: u8) -> Option<[u16; 6]>;
    /// The Overdrive counters character `chr` starts a new game with (kernel `ply_save.bin`), or `None` when the
    /// game's data cannot be read.
    fn thresholds(&mut self, chr: u8) -> Option<[u16; 20]>;

    fn p16(&mut self, at: u32) -> u16 {
        u16::from_le_bytes([self.p8(at), self.p8(at.wrapping_add(1))])
    }
    fn p32(&mut self, at: u32) -> u32 {
        let b = [
            self.p8(at),
            self.p8(at.wrapping_add(1)),
            self.p8(at.wrapping_add(2)),
            self.p8(at.wrapping_add(3)),
        ];
        u32::from_le_bytes(b)
    }
}

impl<S: Source> Peek for Overlay<'_, S> {
    fn p8(&mut self, addr: u32) -> u8 {
        self.read(addr)
    }
    fn status_records(&mut self) -> u32 {
        ms_menu_status_num(self, 0, 0)
    }
    fn command_record(&mut self, cmd: u16) -> u32 {
        excel_command(&*self, cmd)
    }
    fn natural(&mut self, chr: u8) -> Result<[i32; 10], String> {
        Ok(natural(&*self, chr))
    }
    fn next_ap(&mut self, chr: u8) -> Result<i32, String> {
        Ok(ms_get_next_ap(self, i32::from(chr)))
    }
    fn starting(&mut self, chr: u8) -> Option<[u16; 6]> {
        crate::classic::classic().ply_save_learned(chr)
    }
    fn thresholds(&mut self, chr: u8) -> Option<[u16; 20]> {
        crate::classic::classic().ply_save_limit_thresholds("us", chr)
    }
}

/// A [`SaveBackend`] as a [`Peek`].
struct OfBackend<'a, B: SaveBackend + ?Sized>(&'a mut B);

impl<B: SaveBackend + ?Sized> Peek for OfBackend<'_, B> {
    fn p8(&mut self, addr: u32) -> u8 {
        self.0.read_byte(addr)
    }
    fn status_records(&mut self) -> u32 {
        self.0.status_records()
    }
    fn command_record(&mut self, cmd: u16) -> u32 {
        self.0.command_record(cmd)
    }
    fn natural(&mut self, chr: u8) -> Result<[i32; 10], String> {
        self.0.natural_base(chr)
    }
    fn next_ap(&mut self, chr: u8) -> Result<i32, String> {
        self.0.next_ap(chr)
    }
    fn starting(&mut self, chr: u8) -> Option<[u16; 6]> {
        self.0.starting_learned(chr)
    }
    fn thresholds(&mut self, chr: u8) -> Option<[u16; 20]> {
        self.0.limit_thresholds(chr)
    }
}

/// What one character's record and the game's tables say.
#[derive(Debug, Clone)]
struct View {
    joined: bool,
    hp: u32,
    mp: u32,
    max_hp: u32,
    max_mp: u32,
    /// With gear (`+0x2f`).
    stats: [u8; 8],
    /// The save's own bonus: the eight stats, then HP and MP.
    bonus: [i32; 10],
    /// The same ten before the bonus and gear (the sphere grid's, or Yuna's for an aeon).
    pre: [i32; 10],
    /// The auto-ability bits (`+0x4c`).
    flags: u16,
    ap: u32,
    total_ap: u32,
    slv: u8,
    slv_spent: u8,
    /// `MsGetNextAP`; `0` for an aeon.
    next: i32,
    kills: u32,
    mode: u8,
    modes: u32,
    counters: [u16; 20],
}

fn view(p: &mut impl Peek, chr: u8) -> Result<View, String> {
    let rec = ply(chr);
    let name = name_of(chr);
    let mut bonus = [0i32; 10];
    for (k, b) in (0u32..).zip(bonus.iter_mut().take(8)) {
        *b = i32::from(p.p8(rec + BONUS_STAT + k));
    }
    bonus[8] = i32::try_from(p.p32(rec + BONUS_HP))
        .map_err(|_| format!("{name}'s HP bonus does not fit"))?;
    bonus[9] = i32::try_from(p.p32(rec + BONUS_MP))
        .map_err(|_| format!("{name}'s MP bonus does not fit"))?;
    let mut stats = [0u8; 8];
    for (k, s) in (0u32..).zip(stats.iter_mut()) {
        *s = p.p8(rec + STAT + k);
    }
    let mut counters = [0u16; 20];
    for (m, c) in (0u32..).zip(counters.iter_mut()) {
        *c = p.p16(rec + LIMIT_COUNT + 2 * m);
    }
    let flags = p.p16(rec + AP_FLAGS);
    // a party member's values before its own bonus are the sphere grid's: the game's sum less the bonus
    let mut pre = p.natural(chr)?;
    if chr < PARTY_MEMBERS {
        for (x, b) in pre.iter_mut().zip(bonus) {
            *x -= b;
        }
    }
    let next = if chr < PARTY_MEMBERS {
        p.next_ap(chr)?
    } else {
        0
    };
    Ok(View {
        joined: p.p8(rec + PLY_FLAGS) & PLY_FLAG_JOIN != 0,
        hp: p.p32(rec + HP),
        mp: p.p32(rec + MP),
        max_hp: p.p32(rec + MAX_HP),
        max_mp: p.p32(rec + MAX_MP),
        stats,
        bonus,
        pre,
        flags,
        ap: p.p32(rec + AP),
        total_ap: p.p32(rec + TOTAL_AP),
        slv: p.p8(rec + SLV),
        slv_spent: p.p8(rec + SLV_SPENT),
        next,
        kills: p.p32(rec + KILLS),
        mode: p.p8(rec + MODE),
        modes: p.p32(rec + LIMIT_OBTAINED),
        counters,
    })
}

/// The command lists, record by record up to the `0xff` one (as `TkMenuGetCommandOffset` walks them).
fn status_entries(p: &mut impl Peek) -> Vec<StatusEntry> {
    let mut out = Vec::new();
    let mut at = p.status_records();
    if at == 0 {
        return out;
    }
    for _ in 0..MAX_STATUS_RECORDS {
        let kind = p.p8(at);
        if kind == STATUS_END {
            break;
        }
        out.push(StatusEntry {
            kind,
            sub: p.p8(at.wrapping_add(1)),
            cmd: p.p16(at.wrapping_add(2)),
        });
        at = at.wrapping_add(4);
    }
    out
}

/// The four tabs' `st_number.bin` kinds for `chr`: the Abilities page's lists for the party, the Aeons page's for
/// an aeon.
fn kinds_for(chr: u8) -> [u8; 4] {
    if chr >= AEON_FIRST {
        AEON_KINDS
    } else {
        PAGE_KINDS
    }
}

/// The tab (its place and its list) the game files `cmd` under for `chr`, if any.
fn tab_of(entries: &[StatusEntry], chr: u8, cmd: u16) -> Option<(usize, ListRef)> {
    kinds_for(chr)
        .into_iter()
        .enumerate()
        .find_map(|(i, kind)| {
            entries
                .iter()
                .any(|e| e.sub == 0 && e.kind == kind && e.cmd == cmd)
                .then_some((i, ListRef { kind, sub: 0 }))
        })
}

/// Whether `chr` has learnt `cmd` (`MsGetSaveCommand`).
fn is_learned(p: &mut impl Peek, chr: u8, cmd: u16) -> bool {
    curator::command_bit(chr, cmd).is_some_and(|(addr, mask)| p.p16(addr) & mask != 0)
}

/// Whether the learned-command `words` hold `cmd`.
fn word_has(words: &[u16; 6], cmd: u16) -> bool {
    let i = usize::from(cmd & 0xfff);
    words
        .get(i >> 4)
        .is_some_and(|w| w & (1u16 << (i & 0xf)) != 0)
}

/// Whether the sphere grid has taught `cmd` to party member `chr`: the learned words of its `g_BtlAbilityMap`
/// record, which `MsSetSaveParam` adds back into the save at every load.
fn grid_has(p: &mut impl Peek, chr: u8, cmd: u16) -> bool {
    let i = u32::from(cmd & 0xfff);
    if i >= 0x60 || chr >= PARTY_MEMBERS {
        return false;
    }
    let at = curator::ABILITY_MAP + 0x1c * u32::from(chr) + 0x10 + 2 * (i >> 4);
    p.p16(at) & (1u16 << (i & 0xf)) != 0
}

/// Why `chr` cannot forget the learned `cmd` of one of its tabs, in which `learned_here` commands are learned;
/// `start` is what the kernel says the character starts with. `None` when it can.
fn forget_refusal(
    p: &mut impl Peek,
    chr: u8,
    cmd: u16,
    start: Option<[u16; 6]>,
    learned_here: usize,
) -> Option<String> {
    if start.is_none() {
        return Some(REFUSE_NO_START_DATA.to_string());
    }
    if start.is_some_and(|words| word_has(&words, cmd)) {
        return Some(REFUSE_STARTING.to_string());
    }
    let rec = p.command_record(cmd);
    if rec != 0 && p.p8(rec.wrapping_add(0x26)) != 0 {
        return Some(REFUSE_OVERDRIVE.to_string());
    }
    if grid_has(p, chr, cmd) {
        return Some(REFUSE_GRID.to_string());
    }
    if learned_here <= 1 {
        return Some(REFUSE_LAST_IN_TAB.to_string());
    }
    None
}

/// The plain text at `at` (0 ends it), as the status page reads the game's menu text.
fn text_bytes(mem: &impl Mem, at: u32) -> Vec<u8> {
    let mut out = Vec::new();
    if at == 0 {
        return out;
    }
    for i in 0..64u32 {
        let b = mem.read::<u8>(at.wrapping_add(i));
        if b == 0 {
            break;
        }
        out.push(b);
    }
    out
}

fn head(section: &str, chr: u8, joined: bool) -> Map<String, Value> {
    let mut o = Map::new();
    o.insert("ok".into(), json!(true));
    o.insert("op".into(), json!(section));
    o.insert("chr".into(), json!(chr));
    o.insert("name".into(), json!(name_of(chr)));
    o.insert("aeon".into(), json!(chr >= AEON_FIRST));
    o.insert("joined".into(), json!(joined));
    o
}

/// The Attributes page of one character. The stats and maximums are with gear; `base_*` is the same before gear,
/// what an edit sets; `min_*` is the lowest an edit takes (what the sphere grid, or Yuna for an aeon, gives).
/// Aeons have no AP, S.Lv or Overdrive modes of their own (`null`).
fn stats_json(p: &mut impl Peek, chr: u8) -> Result<Value, String> {
    let v = view(p, chr)?;
    let mut o = head("stats", chr, v.joined);
    for (key, val) in [
        ("hp", v.hp),
        ("mp", v.mp),
        ("max_hp", v.max_hp),
        ("max_mp", v.max_mp),
        ("kills", v.kills),
    ] {
        o.insert(key.into(), json!(val));
    }
    for (k, name) in STAT_NAMES.iter().enumerate() {
        o.insert((*name).into(), json!(v.stats[k]));
        o.insert(format!("base_{name}"), json!(v.pre[k] + v.bonus[k]));
        o.insert(format!("min_{name}"), json!(v.pre[k].max(Stat::FLOORS[k])));
    }
    for (key, val) in [
        ("base_max_hp", v.pre[8] + v.bonus[8]),
        ("min_max_hp", v.pre[8]),
        ("base_max_mp", v.pre[9] + v.bonus[9]),
        ("min_max_mp", v.pre[9]),
    ] {
        o.insert(key.into(), json!(val));
    }
    o.insert("limit_max_hp".into(), json!(Stat::MaxHp.limit(v.flags)));
    o.insert("limit_max_mp".into(), json!(Stat::MaxMp.limit(v.flags)));
    if chr >= AEON_FIRST {
        for key in [
            "ap",
            "total_ap",
            "slv",
            "slv_spent",
            "next_ap",
            "overdrive_mode",
            "overdrive_modes",
        ] {
            o.insert(key.into(), Value::Null);
        }
        return Ok(Value::Object(o));
    }
    for (key, val) in [
        ("ap", v.ap),
        ("total_ap", v.total_ap),
        ("slv", u32::from(v.slv)),
        ("slv_spent", u32::from(v.slv_spent)),
    ] {
        o.insert(key.into(), json!(val));
    }
    o.insert("next_ap".into(), json!(v.next));
    o.insert("overdrive_mode".into(), json!(v.mode));
    let need = p.thresholds(chr);
    let mut modes = Vec::new();
    for (m, counter) in (0u8..).zip(v.counters.iter().take(usize::from(MODE_COUNT))) {
        let learned = v.modes >> m & 1 != 0;
        let required = need.map(|t| t[usize::from(m)]).filter(|t| *t != u16::MAX);
        // a learned mode has nothing left, whatever its counter holds
                let left = if learned {
                    Some(0)
                } else if *counter != u16::MAX {
                    Some(*counter)
                } else {
                    None
                };
        modes.push(json!({"mode": m, "learned": learned, "learnable": required.is_some(), "required": required, "left": left}));
    }
    o.insert("overdrive_modes".into(), Value::Array(modes));
    Ok(Value::Object(o))
}

/// The learned abilities of one character, tab by tab: the game's own lists, each command with what can be done
/// with it. Names are the game's text; the host resolves them.
fn abilities_json(p: &mut impl Peek, chr: u8) -> Result<Value, String> {
    let entries = status_entries(p);
    let v = view(p, chr)?;
    let start = p.starting(chr);
    let mut tabs = Vec::new();
    for (kind, label) in kinds_for(chr).into_iter().zip(TAB_NAMES) {
        let cmds = curator::list_commands(&entries, ListRef { kind, sub: 0 });
        let learned_here = cmds.iter().filter(|&&c| is_learned(p, chr, c)).count();
        let mut rows = Vec::new();
        for cmd in cmds {
            let learned = is_learned(p, chr, cmd);
            let refuse = if learned {
                forget_refusal(p, chr, cmd, start, learned_here)
            } else {
                None
            };
            rows.push(json!({
                "cmd": cmd,
                "learned": learned,
                "starting": start.is_some_and(|words| word_has(&words, cmd)),
                "grid": grid_has(p, chr, cmd),
                "can_forget": refuse.is_none(),
                "refuse": refuse,
            }));
        }
        tabs.push(json!({"tab": label, "learned": learned_here, "abilities": rows}));
    }
    let mut o = head("abilities", chr, v.joined);
    o.insert("tabs".into(), Value::Array(tabs));
    Ok(Value::Object(o))
}

/// Reads the `"stats:N"` and `"abilities:N"` sections (`N` a character index, `0..=17`). `Ok(None)` without a game;
/// `Err` for another name or character.
pub(super) fn read_section(src: &impl Source, section: &str) -> Result<Option<Value>, String> {
    let bad = || format!("unknown save editor section '{section}'");
    let (kind, n) = section.split_once(':').ok_or_else(bad)?;
    let chr: u8 = n.parse().map_err(|_| bad())?;
    if usize::from(chr) >= PARTY_NAMES.len() + AEON_NAMES.len() {
        return Err(bad());
    }
    if !game_loaded(src) {
        return Ok(None);
    }
    let mut mem = Overlay::new(src);
    match kind {
        "stats" => {
            let mut out = stats_json(&mut mem, chr)?;
            // the Overdrive modes' names are the game's menu text; the host decodes them
            let kana = (read_u32(src, SAVE_MENU).unwrap_or(0) >> 3) & 1;
            if let Some(modes) = out.get_mut("overdrive_modes").and_then(Value::as_array_mut) {
                for entry in modes {
                    let mode = entry.get("mode").and_then(Value::as_u64).unwrap_or(0);
                    let at = ms_menu_get_text(
                        &mem,
                        1,
                        MODE_TEXT + u32::try_from(mode).unwrap_or(0),
                        kana,
                    );
                    entry["text"] = json!(text_bytes(&mem, at));
                }
            }
            Ok(Some(out))
        }
        "abilities" => Ok(Some(abilities_json(&mut mem, chr)?)),
        _ => Err(bad()),
    }
}

// ---- Edits -------------------------------------------------------------------------------------------------------

fn write16(save: &mut impl SaveBackend, at: u32, v: u16) {
    for (i, b) in (0u32..).zip(v.to_le_bytes()) {
        save.write_byte(at.wrapping_add(i), b);
    }
}

fn write32(save: &mut impl SaveBackend, at: u32, v: u32) {
    for (i, b) in (0u32..).zip(v.to_le_bytes()) {
        save.write_byte(at.wrapping_add(i), b);
    }
}

/// Writes the save's own bonus of `slot` ([`Stat::slot`]).
fn write_bonus(
    save: &mut impl SaveBackend,
    chr: u8,
    slot: usize,
    bonus: u32,
) -> Result<(), String> {
    let rec = ply(chr);
    match slot {
        8 => write32(save, rec + BONUS_HP, bonus),
        9 => write32(save, rec + BONUS_MP, bonus),
        _ => {
            let k = u32::try_from(slot).map_err(|_| "no such stat".to_string())?;
            if k >= 8 {
                return Err("no such stat".to_string());
            }
            let b = u8::try_from(bonus).map_err(|_| "a stat's bonus is a byte".to_string())?;
            save.write_byte(rec + BONUS_STAT + k, b);
        }
    }
    Ok(())
}

fn require_joined(v: &View, chr: u8) -> Result<(), String> {
    if v.joined {
        return Ok(());
    }
    let what = if chr >= AEON_FIRST {
        "has not been obtained yet"
    } else {
        "has not joined the party yet"
    };
    Err(format!("{} {what}", name_of(chr)))
}

/// Only a party member has `what` of their own.
fn require_party(chr: u8, what: &str) -> Result<(), String> {
    if chr == SEYMOUR {
        return Err(REFUSE_SEYMOUR.to_string());
    }
    if chr >= AEON_FIRST {
        return Err(format!("{} is an aeon: aeons have no {what}", name_of(chr)));
    }
    Ok(())
}

fn above_reason(stat: Stat, limit: u32) -> String {
    match (stat, limit) {
        (Stat::MaxHp, HP_MAX) => {
            format!(
                "max HP cannot go above 9,999 ({} with Break HP Limit equipped)",
                comma(HP_MAX_BREAK)
            )
        }
        (Stat::MaxMp, MP_MAX) => {
            format!(
                "max MP cannot go above 999 ({} with Break MP Limit equipped)",
                comma(MP_MAX_BREAK)
            )
        }
        _ => format!("{} cannot go above {}", stat.label(), comma(limit)),
    }
}

fn below_reason(name: &str, label: &str, pre: u32, chr: u8) -> String {
    let why = if chr >= AEON_FIRST {
        "Yuna's stats give it"
    } else {
        "the sphere grid gives it"
    };
    format!("{name}'s {label} cannot go below {}: {why}", comma(pre))
}

/// The HP, MP and maximums before and after an edit.
fn add_hp_mp(out: &mut Map<String, Value>, b: &View, a: &View) {
    for (key, x, y) in [
        ("hp", b.hp, a.hp),
        ("mp", b.mp, a.mp),
        ("max_hp", b.max_hp, a.max_hp),
        ("max_mp", b.max_mp, a.max_mp),
    ] {
        out.insert(format!("{key}_before"), json!(x));
        out.insert(format!("{key}_after"), json!(y));
    }
}

/// The twelve values the game works out for a character, in its record's order: HP, MP, the two maximums, then
/// the eight stats with gear.
fn finals(v: &View) -> [i64; 12] {
    let mut out = [0i64; 12];
    for (x, v) in out.iter_mut().zip([v.hp, v.mp, v.max_hp, v.max_mp]) {
        *x = i64::from(v);
    }
    for (x, s) in out.iter_mut().skip(4).zip(v.stats) {
        *x = i64::from(s);
    }
    out
}

/// Writes value `k` of [`finals`] of character `chr`.
fn write_final(save: &mut impl SaveBackend, chr: u8, k: usize, v: i64) -> Result<(), String> {
    let rec = ply(chr);
    match k {
        0..=3 => write32(
            save,
            rec + [HP, MP, MAX_HP, MAX_MP][k],
            u32::try_from(v).map_err(|_| format!("{}'s value does not fit", name_of(chr)))?,
        ),
        _ => save.write_byte(
            rec + STAT + u32::try_from(k - 4).map_err(|_| "no such stat".to_string())?,
            u8::try_from(v).map_err(|_| format!("{}'s stat does not fit", name_of(chr)))?,
        ),
    }
    Ok(())
}

/// `MsSetSaveParam` writes what it works out. A record holding other values (the module's first notes say when)
/// gets its own back, value for value.
fn keep_record_values(
    save: &mut impl SaveBackend,
    chr: u8,
    held: &View,
    worked: &View,
) -> Result<(), String> {
    for (k, (h, w)) in finals(held).iter().zip(finals(worked).iter()).enumerate() {
        if h != w {
            write_final(save, chr, k, *h)?;
        }
    }
    Ok(())
}

/// What the record holds after an edit of `slot`: the edited value is what the record held moved by what the
/// game moved it, every other value is what the record held, and HP and MP are never above the maximums. For a
/// record that is the game's own arithmetic this is what the game worked out, value for value.
fn moved(
    held: &View,
    before: &View,
    after: &View,
    slot: usize,
    stat: Stat,
) -> Result<[i64; 12], String> {
    let (h, b, a) = (finals(held), finals(before), finals(after));
    let mut out = h;
    let k = match slot {
        8 => 2,
        9 => 3,
        _ => 4 + slot,
    };
    let limit = if slot >= 8 {
        stat.limit(held.flags)
    } else {
        STAT_MAX
    };
    let value = h[k] + a[k] - b[k];
    if value > i64::from(limit) {
        return Err(above_reason(stat, limit));
    }
    let floor = if slot >= 8 { 0 } else { stat.floor() };
    if value < i64::from(floor) {
        return Err(format!(
            "{} cannot go below {}",
            stat.label(),
            floor
        ));
    }
    out[k] = value;
    out[0] = out[0].min(out[2]);
    out[1] = out[1].min(out[3]);
    Ok(out)
}

/// Writes the old bonus back, lets the game work the record out again and (a party member's record) puts back
/// what it held.
fn put_back(
    save: &mut impl SaveBackend,
    chr: u8,
    held: &View,
    slot: usize,
    old: u32,
    keeps: bool,
) {
    let _ = write_bonus(save, chr, slot, old);
    let _ = save.set_save_param(chr);
    if !keeps {
        return;
    }
    if let Ok(worked) = view(&mut OfBackend(save), chr) {
        let _ = keep_record_values(save, chr, held, &worked);
    }
}

/// Lane B484: sets HP, MP, a maximum or one of the eight stats of character `chr`. HP and MP are the current
/// values (`0` HP is refused: it would knock the character out; never above the maximum). A maximum or a stat is
/// set before gear: the bonus is written so the value without gear is `value`, then `MsSetSaveParam` works out
/// what is worn. Refused above the game's maximum for what is worn (9,999 HP and 999 MP unless Break HP / MP
/// Limit) and below what the sphere grid (an aeon: Yuna's stats) already gives. When the game's answer is not
/// what was asked for, the old bonus is written back. For a party member the game's routine runs on the record
/// as it stands first: where the record holds values it would not work out, they are put back, and the edit
/// moves the edited value by what the game moved it (HP and MP never above the maximums), so no other value
/// changes. An aeon's record is left what the game worked out.
pub(super) fn apply_set_stat(
    save: &mut impl SaveBackend,
    chr: u8,
    stat: Stat,
    value: u32,
) -> Result<Value, String> {
    let b = view(&mut OfBackend(save), chr)?;
    require_joined(&b, chr)?;
    let name = name_of(chr);
    let label = stat.label();
    let slot = stat.slot();
    match slot {
        None => {
            let (field, max, cur) = if stat == Stat::Hp {
                (HP, b.max_hp, b.hp)
            } else {
                (MP, b.max_mp, b.mp)
            };
            if stat == Stat::Hp && value == 0 {
                return Err(format!("HP 0 would knock {name} out"));
            }
            if value > max {
                return Err(format!(
                    "{label} cannot go above the maximum ({})",
                    comma(max)
                ));
            }
            if value != cur {
                let at = ply(chr) + field;
                write32(save, at, value);
                if OfBackend(save).p32(at) != value {
                    write32(save, at, cur);
                    return Err(format!(
                        "the game did not take {label} {} for {name}; the old value is back",
                        comma(value)
                    ));
                }
            }
        }
        Some(slot) => {
            let limit = stat.limit(b.flags);
            if value > limit {
                return Err(above_reason(stat, limit));
            }
            let pre = u32::try_from(b.pre[slot])
                .map_err(|_| format!("{name}'s {label} cannot be read"))?;
            if value < stat.floor() {
                return Err(format!("{label} cannot go below {}", stat.floor()));
            }
            if value < pre {
                return Err(below_reason(name, label, pre, chr));
            }
            let keeps = chr < PARTY_MEMBERS;
            if i64::from(b.pre[slot]) + i64::from(b.bonus[slot]) != i64::from(value) {
                let old = u32::try_from(b.bonus[slot])
                    .map_err(|_| format!("{name}'s {label} bonus cannot be read"))?;
                // a party member's record holding values the game would not work out (the sphere grid's
                // totals missing, as a developer save read at boot until lane B490 rebuilt them) keeps
                // them: what the game gives for it as it stands is put back. An aeon's values are Yuna's,
                // worked out again at every battle's end: its record is the game's.
                let stood = if keeps {
                    save.set_save_param(chr)?;
                    let stood = view(&mut OfBackend(save), chr)?;
                    keep_record_values(save, chr, &b, &stood)?;
                    Some(stood)
                } else {
                    None
                };
                write_bonus(save, chr, slot, value - pre)?;
                save.set_save_param(chr)?;
                let a = view(&mut OfBackend(save), chr)?;
                let stored_ok = match slot {
                    8 => a.max_hp <= Stat::MaxHp.limit(a.flags),
                    9 => a.max_mp <= Stat::MaxMp.limit(a.flags),
                    _ => true,
                };
                if a.pre[slot] != b.pre[slot]
                    || i64::from(a.pre[slot]) + i64::from(a.bonus[slot]) != i64::from(value)
                    || a.hp > a.max_hp
                    || a.mp > a.max_mp
                    || !stored_ok
                {
                    put_back(save, chr, &b, slot, old, keeps);
                    return Err(format!(
                        "the game worked out another {label} for {name}; the old value is back"
                    ));
                }
                // what the record holds now: its own values, the edited one moved by what the game moved it
                // (nothing to write where the record was the game's own arithmetic)
                if let Some(stood) = stood {
                    let want = match moved(&b, &stood, &a, slot, stat) {
                        Ok(want) => want,
                        Err(why) => {
                            put_back(save, chr, &b, slot, old, keeps);
                            return Err(why);
                        }
                    };
                    for (k, (w, x)) in want.iter().zip(finals(&a).iter()).enumerate() {
                        if w != x {
                            write_final(save, chr, k, *w)?;
                        }
                    }
                    if finals(&view(&mut OfBackend(save), chr)?) != want {
                        put_back(save, chr, &b, slot, old, keeps);
                        return Err(format!(
                            "the game did not take {label} {} for {name}; the old value is back",
                            comma(value)
                        ));
                    }
                }
            }
        }
    }
    let a = view(&mut OfBackend(save), chr)?;
    let mut out = head("set_stat", chr, b.joined);
    add_hp_mp(&mut out, &b, &a);
    let (before, after, changed) = match slot {
        None => {
            let (x, y) = if stat == Stat::Hp {
                (b.hp, a.hp)
            } else {
                (b.mp, a.mp)
            };
            (x, y, b.hp != a.hp || b.mp != a.mp)
        }
        Some(slot) => {
            out.insert("base_before".into(), json!(b.pre[slot] + b.bonus[slot]));
            out.insert("base_after".into(), json!(a.pre[slot] + a.bonus[slot]));
            let (x, y) = match slot {
                8 => (b.max_hp, a.max_hp),
                9 => (b.max_mp, a.max_mp),
                k => (u32::from(b.stats[k]), u32::from(a.stats[k])),
            };
            (x, y, b.bonus[slot] != a.bonus[slot])
        }
    };
    out.insert("stat".into(), json!(stat.key()));
    out.insert("value".into(), json!(value));
    out.insert("value_before".into(), json!(before));
    out.insert("value_after".into(), json!(after));
    out.insert("changed".into(), json!(changed));
    Ok(Value::Object(out))
}

/// Lane B484: sets a party member's AP. Raising goes through `MsSaveAddAP` (the total AP grows too), which also
/// levels the character up: an AP that would reach the next S.Lv is refused unless the character is at S.Lv 99.
/// Lowering writes the AP alone.
pub(super) fn apply_set_ap(save: &mut impl SaveBackend, chr: u8, ap: u32) -> Result<Value, String> {
    if ap > AP_MAX {
        return Err(format!("AP cannot go above {}", comma(AP_MAX)));
    }
    require_party(chr, "AP")?;
    let b = view(&mut OfBackend(save), chr)?;
    require_joined(&b, chr)?;
    if ap != b.ap {
        let at = ply(chr) + AP;
        if ap < b.ap {
            write32(save, at, ap);
        } else {
            if b.slv < SLV_MAX && b.next > 0 && i64::from(ap) >= i64::from(b.next) {
                return Err(format!(
                    "AP {} would reach the next S.Lv (at {}): set the S.Lv instead",
                    comma(ap),
                    comma(b.next.cast_unsigned())
                ));
            }
            save.add_ap(chr, ap - b.ap)?;
        }
        if OfBackend(save).p32(at) != ap {
            write32(save, ply(chr) + TOTAL_AP, b.total_ap);
            write32(save, at, b.ap);
            return Err(format!(
                "the game did not take AP {} for {}; the old value is back",
                comma(ap),
                name_of(chr)
            ));
        }
    }
    let a = view(&mut OfBackend(save), chr)?;
    let mut out = head("set_ap", chr, b.joined);
    for (key, x, y) in [
        ("ap", b.ap, a.ap),
        ("total_ap", b.total_ap, a.total_ap),
        ("slv", u32::from(b.slv), u32::from(a.slv)),
    ] {
        out.insert(format!("{key}_before"), json!(x));
        out.insert(format!("{key}_after"), json!(y));
    }
    out.insert("next_ap".into(), json!(a.next));
    out.insert("changed".into(), json!(b.ap != a.ap));
    Ok(Value::Object(out))
}

/// Lane B484: sets a party member's S.Lv (`0..=99`). The AP must not already pay for the level after the new
/// one, as in no save: lower the AP first.
pub(super) fn apply_set_slv(
    save: &mut impl SaveBackend,
    chr: u8,
    slv: u8,
) -> Result<Value, String> {
    if slv > SLV_MAX {
        return Err(format!("S.Lv cannot go above {SLV_MAX}"));
    }
    require_party(chr, "S.Lv")?;
    let b = view(&mut OfBackend(save), chr)?;
    require_joined(&b, chr)?;
    if slv != b.slv {
        let at = ply(chr) + SLV;
        save.write_byte(at, slv);
        let a = view(&mut OfBackend(save), chr)?;
        if a.slv != slv {
            return Err(format!(
                "the game did not take S.Lv {slv} for {}; the old value is back",
                name_of(chr)
            ));
        }
        if slv < SLV_MAX && a.next > 0 && i64::from(a.ap) >= i64::from(a.next) {
            save.write_byte(at, b.slv);
            return Err(format!(
                "AP {} already pays for S.Lv {} (needs {}): lower the AP first",
                comma(a.ap),
                slv + 1,
                comma(a.next.cast_unsigned())
            ));
        }
    }
    let a = view(&mut OfBackend(save), chr)?;
    let mut out = head("set_slv", chr, b.joined);
    out.insert("slv_before".into(), json!(b.slv));
    out.insert("slv_after".into(), json!(a.slv));
    out.insert("slv_spent".into(), json!(a.slv_spent));
    out.insert("ap".into(), json!(a.ap));
    out.insert("next_ap".into(), json!(a.next));
    out.insert("changed".into(), json!(b.slv != a.slv));
    Ok(Value::Object(out))
}

/// Lane B484: sets the kill counter (`ply_save +0x54`) of any character but Seymour.
pub(super) fn apply_set_kills(
    save: &mut impl SaveBackend,
    chr: u8,
    kills: u32,
) -> Result<Value, String> {
    if kills > KILLS_MAX {
        return Err(format!("kills cannot go above {}", comma(KILLS_MAX)));
    }
    if chr == SEYMOUR {
        return Err(REFUSE_SEYMOUR.to_string());
    }
    let b = view(&mut OfBackend(save), chr)?;
    require_joined(&b, chr)?;
    if kills != b.kills {
        let at = ply(chr) + KILLS;
        write32(save, at, kills);
        if OfBackend(save).p32(at) != kills {
            write32(save, at, b.kills);
            return Err(format!(
                "the game did not take {} kills for {}; the old value is back",
                comma(kills),
                name_of(chr)
            ));
        }
    }
    let a = view(&mut OfBackend(save), chr)?;
    let mut out = head("set_kills", chr, b.joined);
    out.insert("kills_before".into(), json!(b.kills));
    out.insert("kills_after".into(), json!(a.kills));
    out.insert("changed".into(), json!(b.kills != a.kills));
    Ok(Value::Object(out))
}

/// Lane B484: makes party member `chr` learn or forget Overdrive mode `mode` (`0..=16`), as the game does: the
/// mode's bit (`ply_save +0x88`) with its counter (`+0x60`). Learning sets the bit and the counter at 0;
/// forgetting clears the bit and puts the counter back to the mode's full need (the kernel's `ply_save.bin`), or
/// the game would teach the mode again at the next event. Cannot be forgotten: the mode in use, the last one
/// learned and the one the character starts with. The game never gives a character a mode whose need is `0xffff`.
pub(super) fn apply_set_overdrive_mode(
    save: &mut impl SaveBackend,
    chr: u8,
    mode: u8,
    learned: bool,
) -> Result<Value, String> {
    if mode >= MODE_COUNT {
        return Err(format!("Overdrive modes are 0..={}", MODE_COUNT - 1));
    }
    require_party(chr, "Overdrive mode of their own")?;
    let name = name_of(chr);
    let mut p = OfBackend(save);
    let b = view(&mut p, chr)?;
    require_joined(&b, chr)?;
    let need = p
        .thresholds(chr)
        .ok_or_else(|| REFUSE_NO_OVERDRIVE_DATA.to_string())?[usize::from(mode)];
    let m = usize::from(mode);
    let bit = 1u32 << m;
    if (b.modes & bit != 0) != learned {
        let rec = ply(chr);
        let word_at = rec + LIMIT_OBTAINED + 2 * u32::from(mode >> 4);
        let count_at = rec + LIMIT_COUNT + 2 * u32::from(mode);
        let word = 1u16 << (mode & 15);
        if learned {
            if need == u16::MAX {
                return Err(format!("{name} never learns Overdrive mode {mode}"));
            }
        } else {
            if b.mode == mode {
                return Err(format!(
                    "{name} is using Overdrive mode {mode}: switch first"
                ));
            }
            if need == 0 {
                return Err(format!("{name} starts with Overdrive mode {mode}"));
            }
            if b.modes.count_ones() <= 1 {
                return Err("the last Overdrive mode stays".to_string());
            }
        }
        let word_now = OfBackend(save).p16(word_at);
        let word_new = if learned {
            word_now | word
        } else {
            word_now & !word
        };
        let count_new = if learned { 0 } else { need };
        write16(save, word_at, word_new);
        write16(save, count_at, count_new);
        let a = view(&mut OfBackend(save), chr)?;
        if a.modes & bit == b.modes & bit || a.counters[m] != count_new {
            write16(save, word_at, word_now);
            write16(save, count_at, b.counters[m]);
            return Err(format!(
                "the game did not take Overdrive mode {mode} for {name}; the old state is back"
            ));
        }
    }
    let a = view(&mut OfBackend(save), chr)?;
    let mut out = head("set_overdrive_mode", chr, b.joined);
    out.insert("mode".into(), json!(mode));
    out.insert("learned".into(), json!(learned));
    out.insert("learned_before".into(), json!(b.modes & bit != 0));
    out.insert("modes_before".into(), json!(b.modes));
    out.insert("modes_after".into(), json!(a.modes));
    out.insert("left_after".into(), json!(a.counters[m]));
    out.insert("changed".into(), json!(b.modes != a.modes));
    Ok(Value::Object(out))
}

/// Lane B484: switches party member `chr`'s Overdrive mode to `mode`, which must be one it has learned.
pub(super) fn apply_set_overdrive_current(
    save: &mut impl SaveBackend,
    chr: u8,
    mode: u8,
) -> Result<Value, String> {
    if mode >= MODE_COUNT {
        return Err(format!("Overdrive modes are 0..={}", MODE_COUNT - 1));
    }
    require_party(chr, "Overdrive mode of their own")?;
    let b = view(&mut OfBackend(save), chr)?;
    require_joined(&b, chr)?;
    if b.modes >> mode & 1 == 0 {
        return Err(format!(
            "{} has not learned Overdrive mode {mode}",
            name_of(chr)
        ));
    }
    if b.mode != mode {
        let at = ply(chr) + MODE;
        save.write_byte(at, mode);
        if OfBackend(save).p8(at) != mode {
            save.write_byte(at, b.mode);
            return Err(format!(
                "the game did not switch {} to Overdrive mode {mode}; the old mode is back",
                name_of(chr)
            ));
        }
    }
    let a = view(&mut OfBackend(save), chr)?;
    let mut out = head("set_overdrive_current", chr, b.joined);
    out.insert("mode".into(), json!(mode));
    out.insert("mode_before".into(), json!(b.mode));
    out.insert("mode_after".into(), json!(a.mode));
    out.insert("changed".into(), json!(b.mode != a.mode));
    Ok(Value::Object(out))
}

/// Lane B484: makes `chr` learn the ability `cmd` or forget it, through `MsSetSaveCommand`, for a command of one
/// of the character's tabs (the Abilities page's lists for the party, the Aeons page's for an aeon). Cannot be
/// forgotten: an ability the character starts with (the kernel's `ply_save.bin`), an Overdrive (a command record
/// with an Overdrive cost), one the character's sphere grid teaches (`MsSetSaveParam` adds it back at every
/// load) and the last one learned in its tab.
pub(super) fn apply_set_learned(
    save: &mut impl SaveBackend,
    chr: u8,
    cmd: u16,
    learned: bool,
) -> Result<Value, String> {
    if chr == SEYMOUR {
        return Err(REFUSE_SEYMOUR.to_string());
    }
    let name = name_of(chr);
    let mut p = OfBackend(save);
    let b = view(&mut p, chr)?;
    require_joined(&b, chr)?;
    let entries = status_entries(&mut p);
    let (tab, list) = tab_of(&entries, chr, cmd)
        .ok_or_else(|| format!("0x{cmd:04x} is not on {name}'s Abilities page"))?;
    let in_tab = curator::list_commands(&entries, list);
    let learned_here = in_tab
        .iter()
        .filter(|&&c| is_learned(&mut p, chr, c))
        .count();
    let was = is_learned(&mut p, chr, cmd);
    if was != learned {
        if !learned {
            let start = p.starting(chr);
            if let Some(why) = forget_refusal(&mut p, chr, cmd, start, learned_here) {
                return Err(format!("{name} cannot forget 0x{cmd:04x}: {why}"));
            }
        }
        save.set_save_command(chr, cmd, learned)?;
        if is_learned(&mut OfBackend(save), chr, cmd) != learned {
            save.set_save_command(chr, cmd, was)?;
            let what = if learned { "teach" } else { "forget" };
            return Err(format!(
                "the game did not {what} 0x{cmd:04x} for {name}; the old state is back"
            ));
        }
    }
    let learned_after = in_tab
        .iter()
        .filter(|&&c| is_learned(&mut OfBackend(save), chr, c))
        .count();
    let mut out = head("set_learned", chr, b.joined);
    out.insert("cmd".into(), json!(cmd));
    out.insert("tab".into(), json!(TAB_NAMES[tab]));
    out.insert("learned".into(), json!(learned));
    out.insert("learned_before".into(), json!(was));
    out.insert("learned_in_tab".into(), json!(learned_after));
    out.insert("changed".into(), json!(was != learned));
    Ok(Value::Object(out))
}

// ---- Parsing -----------------------------------------------------------------------------------------------------

/// The characters the sections and edits name: `0..=17`.
const CHARACTERS: u8 = PARTY_MEMBERS + 1 + AEON_NAMES.len() as u8;

fn parse_chr(v: &Value, op: &str) -> Result<u8, String> {
    let n = v.get("chr").and_then(Value::as_u64).ok_or_else(|| {
        format!(
            "{op}: 'chr' must be a character index, 0..={}",
            CHARACTERS - 1
        )
    })?;
    if n >= u64::from(CHARACTERS) {
        return Err(format!(
            "{op}: character index {n} out of range (0 Tidus .. 6 Rikku, 7 Seymour, 8 Valefor .. 17 Mindy)"
        ));
    }
    Ok(u8::try_from(n).unwrap_or(u8::MAX))
}

fn number(v: &Value, field: &str, op: &str) -> Result<u32, String> {
    v.get(field)
        .and_then(Value::as_u64)
        .and_then(|n| u32::try_from(n).ok())
        .ok_or_else(|| format!("{op}: '{field}' must be a whole number, 0 or more"))
}

fn flag(v: &Value, field: &str, op: &str) -> Result<bool, String> {
    v.get(field)
        .and_then(Value::as_bool)
        .ok_or_else(|| format!("{op}: '{field}' must be true or false"))
}

fn parse_mode(v: &Value, op: &str) -> Result<u8, String> {
    let mode = number(v, "mode", op)?;
    if mode >= u32::from(MODE_COUNT) {
        return Err(format!(
            "{op}: 'mode' must be an Overdrive mode, 0..={}",
            MODE_COUNT - 1
        ));
    }
    Ok(u8::try_from(mode).unwrap_or(u8::MAX))
}

pub(super) fn parse_set_stat(v: &Value) -> Result<SaveEdit, String> {
    let chr = parse_chr(v, "set_stat")?;
    let stat = v
        .get("stat")
        .and_then(Value::as_str)
        .and_then(Stat::parse)
        .ok_or_else(|| {
            "set_stat: 'stat' must be hp, mp, max_hp, max_mp or a stat's name (strength, defense, magic, \
             magic_defense, agility, luck, evasion, accuracy)"
                .to_string()
        })?;
    let value = number(v, "value", "set_stat")?;
    Ok(SaveEdit::SetStat { chr, stat, value })
}

pub(super) fn parse_set_ap(v: &Value) -> Result<SaveEdit, String> {
    let value = number(v, "value", "set_ap")?;
    if value > AP_MAX {
        return Err(format!("set_ap: AP cannot go above {}", comma(AP_MAX)));
    }
    Ok(SaveEdit::SetAp {
        chr: parse_chr(v, "set_ap")?,
        ap: value,
    })
}

pub(super) fn parse_set_slv(v: &Value) -> Result<SaveEdit, String> {
    let value = number(v, "value", "set_slv")?;
    if value > u32::from(SLV_MAX) {
        return Err(format!("set_slv: S.Lv cannot go above {SLV_MAX}"));
    }
    Ok(SaveEdit::SetSlv {
        chr: parse_chr(v, "set_slv")?,
        slv: u8::try_from(value).unwrap_or(u8::MAX),
    })
}

pub(super) fn parse_set_kills(v: &Value) -> Result<SaveEdit, String> {
    let value = number(v, "value", "set_kills")?;
    if value > KILLS_MAX {
        return Err(format!(
            "set_kills: kills cannot go above {}",
            comma(KILLS_MAX)
        ));
    }
    Ok(SaveEdit::SetKills {
        chr: parse_chr(v, "set_kills")?,
        kills: value,
    })
}

pub(super) fn parse_set_overdrive_mode(v: &Value) -> Result<SaveEdit, String> {
    Ok(SaveEdit::SetOverdriveMode {
        chr: parse_chr(v, "set_overdrive_mode")?,
        mode: parse_mode(v, "set_overdrive_mode")?,
        learned: flag(v, "learned", "set_overdrive_mode")?,
    })
}

pub(super) fn parse_set_overdrive_current(v: &Value) -> Result<SaveEdit, String> {
    Ok(SaveEdit::SetOverdriveCurrent {
        chr: parse_chr(v, "set_overdrive_current")?,
        mode: parse_mode(v, "set_overdrive_current")?,
    })
}

pub(super) fn parse_set_learned(v: &Value) -> Result<SaveEdit, String> {
    let cmd = number(v, "cmd", "set_learned")?;
    let cmd = u16::try_from(cmd)
        .map_err(|_| "set_learned: 'cmd' must be a command id, 0x3000..=0x3fff".to_string())?;
    Ok(SaveEdit::SetLearned {
        chr: parse_chr(v, "set_learned")?,
        cmd,
        learned: flag(v, "learned", "set_learned")?,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::save_editor::{PLY_FLAG_JOINED, apply_edit, parse_edit};
    use ffx_battle::ability::bridge::ms_set_save_command;
    use ffx_battle::menu::bridge::STATUS_ROM;
    use ffx_battle::minor::bridge::ms_save_add_ap;
    use ffx_battle::save::bridge::{BATTLE_COUNT, EQUIPMENT};
    use ffx_battle::save_param::bridge::{ms_get_chr_ability_map, ms_set_save_param};
    use ffx_bridge::VecMem;

    /// From `0x0110_0000`: the game's main data area, with room for the scratch tables.
    const LEN: usize = 0x0130_0000;
    const BASE: u32 = 0x0110_0000;
    const PLY_ROM_T: u32 = 0x0180_0000;
    const STATUS_T: u32 = 0x0180_1000;
    const COMMAND_T: u32 = 0x0180_2000;
    const SUM_ASSURE_T: u32 = 0x0181_0000;
    const A_ABILITY_T: u32 = 0x0181_2000;
    const SCRATCH: u32 = 0x0181_4000;
    /// Where a character's learned-command words start (`ply_save +0x3e`).
    const LEARNED: u32 = 0x3e;

    /// The shipped `st_number.bin` lists the editor works with (the game's own, as dumped).
    const SKILL: [u16; 22] = [
        0x3008, 0x3009, 0x300a, 0x300c, 0x300d, 0x300e, 0x300b, 0x300f, 0x3006, 0x3007, 0x305a,
        0x305b, 0x305c, 0x305d, 0x3010, 0x3011, 0x3012, 0x3013, 0x3059, 0x3014, 0x305e, 0x3015,
    ];
    const SPECIAL: [u16; 22] = [
        0x3016, 0x3017, 0x3018, 0x3019, 0x301a, 0x301b, 0x301c, 0x301d, 0x301e, 0x301f, 0x3020,
        0x3022, 0x3023, 0x3024, 0x3025, 0x3026, 0x3027, 0x3028, 0x3058, 0x305f, 0x3029, 0x302a,
    ];
    const BLACK: [u16; 19] = [
        0x3042, 0x3043, 0x3044, 0x3041, 0x3045, 0x3047, 0x3048, 0x3046, 0x3049, 0x304b, 0x304c,
        0x304a, 0x304d, 0x304e, 0x304f, 0x3050, 0x3051, 0x3052, 0x3053,
    ];
    const WHITE: [u16; 22] = [
        0x302b, 0x302c, 0x302d, 0x302f, 0x3030, 0x3031, 0x302e, 0x3032, 0x3033, 0x3034, 0x3035,
        0x3036, 0x3037, 0x3038, 0x3039, 0x303a, 0x303b, 0x303c, 0x303d, 0x303e, 0x303f, 0x3040,
    ];
    const AEON_SKILL: [u16; 19] = [
        0x3008, 0x3009, 0x300a, 0x300c, 0x300d, 0x300e, 0x300b, 0x300f, 0x3006, 0x3007, 0x305a,
        0x305b, 0x305c, 0x305d, 0x3010, 0x3011, 0x3012, 0x3013, 0x3059,
    ];
    const AEON_SPECIAL: [u16; 9] = [
        0x3019, 0x301a, 0x301b, 0x301c, 0x301d, 0x301e, 0x301f, 0x3020, 0x3029,
    ];

    /// `(kind, sub, commands)`: the four party tabs, the four aeon tabs, and three lists that are no tab.
    const LISTS: [(u8, u8, &[u16]); 11] = [
        (0x40, 0, &SKILL),
        (0x41, 0, &SPECIAL),
        (0x44, 0, &BLACK),
        (0x45, 0, &WHITE),
        (0x42, 0, &AEON_SKILL),
        (0x43, 0, &AEON_SPECIAL),
        (0x46, 0, &BLACK),
        (0x47, 0, &WHITE),
        (0x00, 0, &[0x3060, 0x3061, 0x3062, 0x3063]),
        (0x03, 0, &[0x3068, 0x3069, 0x306a]),
        (0x00, 0x48, &[0x3000]),
    ];

    /// A table in the `MsGetExcelData` layout: ids `0..=last`, `stride` bytes each, the data `0x20` bytes after
    /// the table's own header.
    fn table(mem: &mut VecMem, at: u32, last: u16, stride: u16) {
        mem.write(at, 1i16);
        mem.write(at + 8, 0u16);
        mem.write(at + 10, last);
        mem.write(at + 12, stride);
        mem.write(at + 14, 0u16);
        mem.write(at + 16, 0x20u32);
    }

    /// `st_number.bin` as the game reads it: 4-byte records, `0xff` at the end.
    fn status_table(mem: &mut VecMem) {
        let records: usize = LISTS.iter().map(|(_, _, list)| list.len()).sum::<usize>() + 1;
        table(mem, STATUS_T, u16::try_from(records - 1).unwrap(), 4);
        let mut at = STATUS_T + 0x20;
        for (kind, sub, cmds) in LISTS {
            for cmd in cmds {
                mem.write_bytes(
                    at,
                    &[
                        kind,
                        sub,
                        u8::try_from(cmd & 0xff).unwrap(),
                        u8::try_from(cmd >> 8).unwrap(),
                    ],
                );
                at += 4;
            }
        }
        mem.write(at, STATUS_END);
        mem.write(STATUS_ROM.sym, STATUS_T);
    }

    /// Game memory with a loaded room, the tables the rules read and every character's record worked out by the
    /// game's own routine: a small save to edit.
    struct StatsBackend {
        mem: VecMem,
        /// The learned-command words each character starts a new game with (the kernel's `ply_save.bin`).
        start: [Option<[u16; 6]>; 18],
        /// Each party member's Overdrive counters as a new game starts (the kernel's `ply_save.bin`).
        thresholds: [Option<[u16; 20]>; 18],
        /// A game that loses writes and calls: the edits must notice and refuse.
        loses_writes: bool,
    }

    impl StatsBackend {
        fn new() -> Self {
            let mut mem = VecMem::new(BASE, LEN);
            mem.write(crate::map_jump::CURRENT_MAP, 1u32);
            // ply_rom: ten AP a level; every aeon at half of Yuna's HP and MP and with Yuna's stats whole
            table(&mut mem, PLY_ROM_T, 17, 0x40);
            for chr in 0..18u32 {
                let r = PLY_ROM_T + 0x20 + 0x40 * chr;
                mem.write(r + 0x13, 10u8);
                if chr >= 8 {
                    mem.write(r + 0x19, 50u8);
                    mem.write(r + 0x1b, 50u8);
                    for o in [0x1c, 0x1e, 0x20, 0x22, 0x24, 0x26, 0x28] {
                        // a stat is the sum the game forms over 255 (nothing here, as with the game's own divisors), then Yuna's whole
                        mem.write(r + o, 255u8);
                        mem.write(r + o + 1, 10u8);
                    }
                }
            }
            mem.write(ffx_battle::menu::bridge::PLY_ROM.sym, PLY_ROM_T);
            // sum_assure: record `id` floors HP at 60 + id, MP at 5 + id and every stat at 20 + id
            table(&mut mem, SUM_ASSURE_T, 199, 0x10);
            for id in 0..200u32 {
                let r = SUM_ASSURE_T + 0x20 + 0x10 * id;
                mem.write(r, u16::try_from(60 + id).unwrap());
                mem.write(r + 2, u16::try_from(5 + id).unwrap());
                for o in 4..=10u32 {
                    mem.write(r + o, u8::try_from(20 + id).unwrap());
                }
            }
            mem.write(SUM_ASSURE.sym, SUM_ASSURE_T);
            // command.bin: one Overdrive cost, on 0x300c
            table(&mut mem, COMMAND_T, 0xff, 0x60);
            mem.write(COMMAND_T + 0x20 + 0x60 * 0x0c + 0x26, 1u8);
            mem.write(crate::abilities::COMMAND_TABLE, COMMAND_T);
            status_table(&mut mem);
            // every character joined, no weapon or armour, 100 HP, 10 MP and 5 of every stat before the grid
            for chr in 0..18u8 {
                let p = ply(chr);
                mem.write(p + BONUS_HP, 100u32);
                mem.write(p + BONUS_MP, 10u32);
                mem.write_bytes(p + BONUS_STAT, &[5; 8]);
                mem.write(p + PLY_FLAGS, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
                mem.write(p + 0x2d, 0xffu8);
                mem.write(p + 0x2e, 0xffu8);
                for mode in 0..20u32 {
                    mem.write(p + LIMIT_COUNT + 2 * mode, u16::MAX);
                }
            }
            // Tidus: 200 HP, no stat bonus, a grid of 10 HP nodes, 4 MP nodes, 5 Strength, 3 Agility and the node
            // that teaches 0x300a
            let t = ply(0);
            mem.write(t + BONUS_HP, 200u32);
            mem.write_bytes(t + BONUS_STAT, &[0; 8]);
            let g = curator::ABILITY_MAP;
            mem.write(g, 10i32);
            mem.write(g + 4, 4i32);
            mem.write_bytes(g + 8, &[5, 0, 0, 0, 3, 0, 0, 0]);
            mem.write(g + 0x10, 1u16 << 10);
            // Yuna: 20 MP and the stats the aeons are worked out from
            mem.write(ply(1) + BONUS_MP, 20u32);
            mem.write_bytes(ply(1) + BONUS_STAT, &[23, 23, 23, 23, 23, 17, 23, 23]);
            // aeons: no bonus of their own
            for chr in 8..18u8 {
                let p = ply(chr);
                mem.write(p + BONUS_HP, 0u32);
                mem.write(p + BONUS_MP, 0u32);
                mem.write_bytes(p + BONUS_STAT, &[0; 8]);
            }
            for chr in 0..18u32 {
                ms_set_save_param(&mut mem, chr);
            }
            // then everyone is at full HP and MP
            for chr in 0..18u8 {
                let p = ply(chr);
                let hp: u32 = mem.read(p + MAX_HP);
                let mp: u32 = mem.read(p + MAX_MP);
                mem.write(p + HP, hp);
                mem.write(p + MP, mp);
            }
            // Tidus: AP 40 of 500 towards S.Lv 3 (2 spent), 6 kills, Stoic (mode 2) in use, mode 3 eight events short
            mem.write(t + TOTAL_AP, 500u32);
            mem.write(t + AP, 40u32);
            mem.write(t + SLV, 3u8);
            mem.write(t + SLV_SPENT, 2u8);
            mem.write(t + KILLS, 6u32);
            mem.write(t + MODE, 2u8);
            mem.write(t + LIMIT_OBTAINED, 1u32 << 2);
            mem.write(t + LIMIT_COUNT + 2 * 3, 12u16);
            for (chr, cmd) in [
                (0u32, 0x3008u32),
                (0, 0x3009),
                (0, 0x300a),
                (1, 0x302b),
                (8, 0x3041),
                (8, 0x3006),
                (8, 0x3007),
            ] {
                ms_set_save_command(&mut mem, chr, cmd, 1);
            }
            let mut start = [Some([0u16; 6]); 18];
            start[0] = Some([1 << 8, 0, 0, 0, 0, 0]);
            start[8] = Some([1 << 6, 0, 0, 0, 1 << 1, 0]);
            let mut thresholds = [Some([u16::MAX; 20]); 18];
            thresholds[0] = Some([
                10,
                u16::MAX,
                0,
                20,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
                u16::MAX,
            ]);
            Self {
                mem,
                start,
                thresholds,
                loses_writes: false,
            }
        }

        fn whole(&self) -> Vec<u8> {
            self.mem.bytes.clone()
        }
    }

    impl SaveBackend for StatsBackend {
        fn current_map(&mut self) -> u32 {
            1
        }
        fn read_byte(&mut self, addr: u32) -> u8 {
            self.mem.read(addr)
        }
        fn write_byte(&mut self, addr: u32, val: u8) {
            if !self.loses_writes {
                self.mem.write(addr, val);
            }
        }
        fn set_ply_join(&mut self, _chr: u8, _on: bool) -> Result<(), String> {
            unreachable!("slice 1's edits")
        }
        fn exchange_party(&mut self, _chr: u8, _slot: i32) -> Result<u32, String> {
            unreachable!("slice 1's edits")
        }
        fn refresh_menu_party(&mut self) -> Result<(), String> {
            unreachable!("slice 1's edits")
        }
        fn room_flags(&mut self) -> Result<Vec<crate::room_flags::RoomFlag>, String> {
            unreachable!("lane B445's edits")
        }
        fn reload_room(&mut self, _map: u16, _entrance: u8) -> Result<String, String> {
            unreachable!("lane B445's edits")
        }
        fn save_item_use(&mut self, _item: u32, _n: i32) -> Result<i32, String> {
            unreachable!("slice 4's edits")
        }
        fn important_get(&mut self, _id: u32) -> Result<u32, String> {
            unreachable!("slice 4's edits")
        }
        fn important_set(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's edits")
        }
        fn important_reset(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's edits")
        }
        fn tk_important_set(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's edits")
        }
        // slice 2: the game's own routines, ported in ffx-rust
        fn status_records(&mut self) -> u32 {
            ms_menu_status_num(&mut self.mem, 0, 0)
        }
        fn command_record(&mut self, cmd: u16) -> u32 {
            excel_command(&self.mem, cmd)
        }
        fn starting_learned(&mut self, chr: u8) -> Option<[u16; 6]> {
            self.start[usize::from(chr)]
        }
        fn limit_thresholds(&mut self, chr: u8) -> Option<[u16; 20]> {
            self.thresholds[usize::from(chr)]
        }
        fn set_save_param(&mut self, chr: u8) -> Result<(), String> {
            if !self.loses_writes {
                ms_set_save_param(&mut self.mem, u32::from(chr));
            }
            Ok(())
        }
        fn natural_base(&mut self, chr: u8) -> Result<[i32; 10], String> {
            Ok(natural(&self.mem, chr))
        }
        fn next_ap(&mut self, chr: u8) -> Result<i32, String> {
            Ok(ms_get_next_ap(&mut self.mem, i32::from(chr)))
        }
        fn add_ap(&mut self, chr: u8, n: u32) -> Result<(), String> {
            if !self.loses_writes {
                ms_save_add_ap(&mut self.mem, u32::from(chr), n);
            }
            Ok(())
        }
        fn set_save_command(&mut self, chr: u8, cmd: u16, on: bool) -> Result<(), String> {
            if !self.loses_writes {
                ms_set_save_command(&mut self.mem, u32::from(chr), u32::from(cmd), u32::from(on));
            }
            Ok(())
        }
    }

    /// Game memory as a read-only [`Source`].
    struct MemSrc<'a>(&'a VecMem);

    impl Source for MemSrc<'_> {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            self.0.read_bytes(addr, out);
            true
        }
    }

    /// The bytes that changed, as (address, before, after).
    fn changed(before: &[u8], after: &[u8]) -> Vec<(u32, u8, u8)> {
        before
            .iter()
            .zip(after)
            .enumerate()
            .filter(|(_, (a, b))| a != b)
            .map(|(i, (a, b))| (BASE + u32::try_from(i).unwrap(), *a, *b))
            .collect()
    }

    fn edit(b: &mut StatsBackend, e: SaveEdit) -> Result<Value, String> {
        apply_edit(b, &e)
    }

    /// Tidus wears a weapon with Break HP Limit, Break MP Limit and HP +20%.
    fn wear_break_weapon(b: &mut StatsBackend) {
        let m = &mut b.mem;
        // a_ability: id 1 is Break HP Limit and Break MP Limit (the word at +0x64, bits 9 and 10); id 2 is HP +20%
        table(m, A_ABILITY_T, 2, 0x6c);
        m.write(A_ABILITY_T + 0x20 + 0x6c + 0x64, 0x0600u16);
        m.write(A_ABILITY_T + 0x20 + 2 * 0x6c + 0x55, 20u8);
        m.write(A_ABILITY_T + 0x20 + 2 * 0x6c + 0x56, 1u16 << 8);
        m.write(ffx_kernel::bridge::A_ABILITY.sym, A_ABILITY_T);
        // equipment slot 0, Tidus's weapon: in use, with both abilities
        let slot = EQUIPMENT.sym;
        m.write(slot + 2, 1u8);
        m.write(slot + 0xe, 2u16);
        m.write(slot + 0x10, 1u16);
        m.write(slot + 0x12, 0xffffu16);
        m.write(slot + 0x14, 0xffffu16);
        m.write(ply(0) + 0x2d, 0u8);
        ms_set_save_param(&mut b.mem, 0);
    }

    /// The sizes of a character's four tabs.
    fn sizes(out: &Value) -> Vec<usize> {
        out["tabs"]
            .as_array()
            .expect("tabs")
            .iter()
            .map(|t| t["abilities"].as_array().expect("abilities").len())
            .collect()
    }

    /// The same JSON with single quotes, which the tests are written with.
    fn j(text: &str) -> String {
        text.replace('\'', "\"")
    }

    // ---- reads --------------------------------------------------------------------------------------------------

    #[test]
    fn stats_section_reads_the_record() {
        let mut b = StatsBackend::new();
        let out = read_section(&MemSrc(&b.mem), "stats:0")
            .expect("stats:0")
            .expect("a game is loaded");
        for (key, want) in [
            ("hp", 700),
            ("mp", 30),
            ("max_hp", 700),
            ("max_mp", 30),
            ("strength", 5),
            ("defense", 1),
            ("magic", 1),
            ("magic_defense", 1),
            ("agility", 3),
            ("luck", 1),
            ("evasion", 0),
            ("accuracy", 1),
            ("base_max_hp", 700),
            ("min_max_hp", 500),
            ("base_strength", 5),
            ("min_strength", 5),
            ("min_agility", 3),
            ("min_luck", 1), ("min_evasion", 0),
            ("limit_max_hp", 9_999),
            ("limit_max_mp", 999),
            ("ap", 40),
            ("total_ap", 500),
            ("slv", 3),
            ("slv_spent", 2),
            ("next_ap", 60),
            ("kills", 6),
            ("overdrive_mode", 2),
        ] {
            assert_eq!(out[key], json!(want), "{key}");
        }
        assert_eq!(
            (
                out["name"].clone(),
                out["aeon"].clone(),
                out["joined"].clone()
            ),
            (json!("Tidus"), json!(false), json!(true))
        );
        // the names are the game's menu text: empty here, where no text is loaded
        let modes = out["overdrive_modes"].as_array().expect("17 modes");
        assert_eq!(modes.len(), 17);
        assert_eq!(
            (
                modes[2]["learned"].clone(),
                modes[0]["learned"].clone(),
                modes[2]["text"].clone()
            ),
            (json!(true), json!(false), json!(Vec::<u8>::new()))
        );
        // through a backend the kernel's counters show what is left to learn
        let v = stats_json(&mut OfBackend(&mut b), 0).unwrap();
        let modes = v["overdrive_modes"].as_array().unwrap();
        assert_eq!(
            (
                modes[0].clone(),
                modes[1].clone(),
                modes[2].clone(),
                modes[3].clone()
            ),
            (
                json!({"mode": 0, "learned": false, "learnable": true, "required": 10, "left": null}),
                json!({"mode": 1, "learned": false, "learnable": false, "required": null, "left": null}),
                json!({"mode": 2, "learned": true, "learnable": true, "required": 0, "left": 0}),
                json!({"mode": 3, "learned": false, "learnable": true, "required": 20, "left": 12}),
            )
        );
        // an aeon: Yuna's values, and no AP, S.Lv or Overdrive modes of its own
        let v = read_section(&MemSrc(&b.mem), "stats:8").unwrap().unwrap();
        assert_eq!(
            (v["name"].clone(), v["aeon"].clone()),
            (json!("Valefor"), json!(true))
        );
        for (key, want) in [
            ("hp", 50),
            ("max_hp", 50),
            ("mp", 10),
            ("max_mp", 10),
            ("strength", 23),
            ("luck", 17),
            ("base_strength", 23),
            ("min_max_hp", 50),
            ("min_strength", 23),
            ("kills", 0),
        ] {
            assert_eq!(v[key], json!(want), "{key}");
        }
        for key in [
            "ap",
            "total_ap",
            "slv",
            "slv_spent",
            "next_ap",
            "overdrive_mode",
            "overdrive_modes",
        ] {
            assert!(v[key].is_null(), "{key}");
        }
        // another name is no section of this slice; without a game there is nothing to read
        assert_eq!(
            read_section(&MemSrc(&b.mem), "stats:18"),
            Err("unknown save editor section 'stats:18'".to_string())
        );
        assert_eq!(
            read_section(&MemSrc(&b.mem), "stats:x"),
            Err("unknown save editor section 'stats:x'".to_string())
        );
        assert_eq!(
            read_section(&MemSrc(&b.mem), "abilities:18"),
            Err("unknown save editor section 'abilities:18'".to_string())
        );
        assert_eq!(
            read_section(&MemSrc(&b.mem), "items:0"),
            Err("unknown save editor section 'items:0'".to_string())
        );
        b.mem.write(crate::map_jump::CURRENT_MAP, 0u32);
        assert_eq!(read_section(&MemSrc(&b.mem), "abilities:0"), Ok(None));
    }

    // ---- HP, MP, the maximums and the stats ----------------------------------------------------------------------

    #[test]
    fn hp_and_mp_write_the_current_values_only() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        // HP 700 → 500: the two bytes of +0x1c that differ, nothing else
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::Hp,
                value: 500,
            },
        )
        .expect("HP 500");
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(t + HP, 0xbc, 0xf4), (t + HP + 1, 0x02, 0x01)]
        );
        assert_eq!(
            (
                r["hp_before"].clone(),
                r["hp_after"].clone(),
                r["changed"].clone()
            ),
            (json!(700), json!(500), json!(true))
        );
        // MP 30 → 0
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::Mp,
                value: 0,
            },
        )
        .expect("MP 0");
        assert_eq!(changed(&before, &b.whole()), vec![(t + MP, 0x1e, 0x00)]);
        // the same value again changes nothing
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::Mp,
                value: 0,
            },
        )
        .unwrap();
        assert_eq!(
            (changed(&before, &b.whole()), r["changed"].clone()),
            (vec![], json!(false))
        );
        // refused, memory untouched: HP 0 (knocked out), HP and MP above the maximum
        let before = b.whole();
        for (stat, value, why) in [
            (Stat::Hp, 0, "HP 0 would knock Tidus out"),
            (Stat::Hp, 701, "HP cannot go above the maximum (700)"),
            (Stat::Mp, 31, "MP cannot go above the maximum (30)"),
        ] {
            assert_eq!(
                edit(
                    &mut b,
                    SaveEdit::SetStat {
                        chr: 0,
                        stat,
                        value
                    }
                )
                .unwrap_err(),
                why
            );
        }
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // a character who has not joined and an aeon not obtained are left alone
        b.mem.write(ply(6) + PLY_FLAGS, PLY_FLAG_JOINED);
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 6,
                    stat: Stat::Hp,
                    value: 50
                }
            )
            .unwrap_err(),
            "Rikku has not joined the party yet"
        );
        b.mem.write(ply(9) + PLY_FLAGS, 0u8);
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 9,
                    stat: Stat::Hp,
                    value: 5
                }
            )
            .unwrap_err(),
            "Ifrit has not been obtained yet"
        );
        // a game that loses the write: refused, and the old value is written back
        let before = b.whole();
        b.loses_writes = true;
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::Hp,
                    value: 400
                }
            )
            .unwrap_err(),
            "the game did not take HP 400 for Tidus; the old value is back"
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
    }

    #[test]
    fn maximums_and_stats_write_the_bonus_and_the_game_recomputes() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        // max HP 700 → 9,999: the bonus is the value less the grid's 500; MsSetSaveParam writes the new maximum
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 9_999,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + BONUS_HP, 0xc8, 0x1b),
                (t + BONUS_HP + 1, 0x00, 0x25),
                (t + MAX_HP, 0xbc, 0x0f), (t + MAX_HP + 1, 0x02, 0x27)
            ]
        );
        assert_eq!(
            (
                r["max_hp_before"].clone(),
                r["max_hp_after"].clone(),
                r["base_after"].clone(),
                r["hp_after"].clone()
            ),
            (json!(700), json!(9_999), json!(9_999), json!(700))
        );
        // lowering the maximum below the current HP brings the HP down with it, as the game's own routine does
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 600,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + BONUS_HP, 0x1b, 0x64),
                (t + BONUS_HP + 1, 0x25, 0x00),
                (t + HP, 0xbc, 0x58),
                (t + MAX_HP, 0x0f, 0x58), (t + MAX_HP + 1, 0x27, 0x02)
            ]
        );
        assert_eq!(
            (r["max_hp_after"].clone(), r["hp_after"].clone()),
            (json!(600), json!(600))
        );
        // max MP 30 → 999
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxMp,
                value: 999,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + BONUS_MP, 0x0a, 0xd3),
                (t + BONUS_MP + 1, 0x00, 0x03),
                (t + MAX_MP, 0x1e, 0xe7),
                (t + MAX_MP + 1, 0x00, 0x03)
            ]
        );
        // Strength 5 → 255 is one bonus byte and one stat byte
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::Strength,
                value: 255,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(t + BONUS_STAT, 0x00, 0xfa), (t + STAT, 0x05, 0xff)]
        );
        assert_eq!(
            (r["value_before"].clone(), r["value_after"].clone()),
            (json!(5), json!(255))
        );
        let before = b.whole();
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::Strength,
                    value: 255
                }
            )
            .unwrap()["changed"],
            false
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // Evasion may be 0 (every other stat is 1 at least): Auron's 5 → 0
        let a = ply(2);
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 2, stat: Stat::Evasion, value: 0,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(a + BONUS_STAT + 6, 0x05, 0x00), (a + STAT + 6, 0x05, 0x00)]
        );
        // the game's maximums for what is worn, and what the grid already gives
        let before = b.whole();
        for (stat, value, why) in [
            (
                Stat::MaxHp,
                10_000,
                "max HP cannot go above 9,999 (99,999 with Break HP Limit equipped)",
            ),
            (
                Stat::MaxMp,
                1_000,
                "max MP cannot go above 999 (9,999 with Break MP Limit equipped)",
            ),
            (Stat::Strength, 256, "Strength cannot go above 255"), (Stat::Luck, 0, "Luck cannot go below 1"),
            (
                Stat::MaxHp,
                499,
                "Tidus's max HP cannot go below 500: the sphere grid gives it",
            ),
            (
                Stat::Strength,
                4,
                "Tidus's Strength cannot go below 5: the sphere grid gives it",
            ),
        ] {
            assert_eq!(
                edit(
                    &mut b,
                    SaveEdit::SetStat {
                        chr: 0,
                        stat,
                        value
                    }
                )
                .unwrap_err(),
                why
            );
        }
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // the lowest the grid allows is fine: no bonus of his own
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 500,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + BONUS_HP, 0x64, 0x00),
                (t + HP, 0x58, 0xf4),
                (t + HP + 1, 0x02, 0x01),
                (t + MAX_HP, 0x58, 0xf4),
                (t + MAX_HP + 1, 0x02, 0x01)
            ]
        );
        assert_eq!(b.mem.read::<u32>(t + BONUS_HP), 0);
    }

    #[test]
    fn a_record_holding_other_values_keeps_them_and_moves_the_edited_one() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        // a record the game would not work out, as a developer save read after the developers' loader at
        // boot while the sphere grid's totals were missing (until lane B490: save 108 held 4,420 HP and
        // Strength 55 where 520 and 15 were read before gear). Here Tidus holds 4,420 HP and MP and
        // Strength 55, where his bonus and the grid give 700, 30 and 5 (what MsSetSaveParam works out for him)
        for at in [HP, MAX_HP] {
            b.mem.write(t + at, 4_420u32);
        }
        for at in [MP, MAX_MP] {
            b.mem.write(t + at, 244u32);
        }
        b.mem.write(t + STAT, 55u8);
        // Strength 5 → 6: one bonus byte, and 55 → 56; HP, MP and the other stats are not touched
        let held = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::Strength,
                value: 6,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&held, &b.whole()),
            vec![(t + BONUS_STAT, 0x00, 0x01), (t + STAT, 55, 56)]
        );
        assert_eq!(
            (
                r["value_before"].clone(),
                r["value_after"].clone(),
                r["base_after"].clone(),
                r["hp_after"].clone(),
                r["mp_after"].clone(),
                r["max_hp_after"].clone()
            ),
            (
                json!(55),
                json!(56),
                json!(6),
                json!(4_420),
                json!(244),
                json!(4_420)
            )
        );
        // max HP 700 → 800: the bonus, and 4,420 → 4,520; the HP stays 4,420
        let held = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 800,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&held, &b.whole()),
            vec![
                (t + BONUS_HP, 0xc8, 0x2c),
                (t + BONUS_HP + 1, 0x00, 0x01),
                (t + MAX_HP, 0x44, 0xa8)
            ]
        );
        assert_eq!(
            (r["max_hp_after"].clone(), r["hp_after"].clone()),
            (json!(4_520), json!(4_420))
        );
        // 800 → 650: 4,370, and the HP comes down with the maximum, as the game's own routine brings it
        let held = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 650,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&held, &b.whole()),
            vec![
                (t + BONUS_HP, 0x2c, 0x96),
                (t + BONUS_HP + 1, 0x01, 0x00),
                (t + HP, 0x44, 0x12),
                (t + MAX_HP, 0xa8, 0x12)
            ]
        );
        assert_eq!(
            (r["max_hp_after"].clone(), r["hp_after"].clone()),
            (json!(4_370), json!(4_370))
        );
        // the game's maximums hold for the record's values too: refused, and nothing changes
        let held = b.whole();
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::MaxHp,
                    value: 9_999
                }
            )
            .unwrap_err(),
            "max HP cannot go above 9,999 (99,999 with Break HP Limit equipped)"
        );
        assert_eq!(changed(&held, &b.whole()), vec![]);
        b.mem.write(t + STAT, 255u8);
        let held = b.whole();
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::Strength,
                    value: 7
                }
            )
            .unwrap_err(),
            "Strength cannot go above 255"
        );
        assert_eq!(changed(&held, &b.whole()), vec![]);
        // with HP +20% worn the game moves the maximum by a fifth more: 650 → 700 is 4,370 → 4,430
        wear_break_weapon(&mut b);
        for at in [HP, MAX_HP] {
            b.mem.write(t + at, 4_370u32);
        }
        let held = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 700,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&held, &b.whole()),
            vec![(t + BONUS_HP, 0x96, 0xc8), (t + MAX_HP, 0x12, 0x4e)]
        );
        assert_eq!(
            (r["max_hp_after"].clone(), r["hp_after"].clone()),
            (json!(4_430), json!(4_370))
        );
        // a game that loses the write: nothing changes, and the refusal says the old value is back
        b.loses_writes = true;
        let held = b.whole();
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::Strength,
                    value: 7
                }
            )
            .unwrap_err(),
            "the game worked out another Strength for Tidus; the old value is back"
        );
        assert_eq!(changed(&held, &b.whole()), vec![]);
    }

    #[test]
    fn an_aeons_record_is_what_the_game_works_out_after_an_edit() {
        let mut b = StatsBackend::new();
        let v = ply(8);
        // another tool's Valefor: Strength 200 and 4,420 HP; the game gives him Strength 23 and 50 HP from Yuna
        b.mem.write(v + STAT, 200u8);
        for at in [HP, MAX_HP] {
            b.mem.write(v + at, 4_420u32);
        }
        let held = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 8,
                stat: Stat::Strength,
                value: 53,
            },
        )
        .unwrap();
        // the bonus byte, and the game's values: Strength 53 and 50 HP, as after every battle
        assert_eq!(
            changed(&held, &b.whole()),
            vec![
                (v + BONUS_STAT, 0x00, 0x1e),
                (v + HP, 0x44, 0x32),
                (v + HP + 1, 0x11, 0x00),
                (v + MAX_HP, 0x44, 0x32),
                (v + MAX_HP + 1, 0x11, 0x00),
                (v + STAT, 200, 53)
            ]
        );
        assert_eq!(
            (
                r["value_after"].clone(),
                r["hp_after"].clone(),
                r["max_hp_after"].clone()
            ),
            (json!(53), json!(50), json!(50))
        );
    }

    #[test]
    fn break_limits_follow_the_worn_gear() {
        let mut b = StatsBackend::new();
        wear_break_weapon(&mut b);
        let t = ply(0);
        assert_eq!(
            (
                b.mem.read::<u32>(t + MAX_HP),
                b.mem.read::<u16>(t + AP_FLAGS)
            ),
            (840, 0x0600)
        );
        // with Break HP Limit: up to 99,999 before gear; the gear's +20% is the game's own on top
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 50_000,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + BONUS_HP, 0xc8, 0x5c), (t + BONUS_HP + 1, 0x00, 0xc1),
                (t + MAX_HP, 0x48, 0x60),
                (t + MAX_HP + 1, 0x03, 0xea)
            ]
        );
        assert_eq!(
            (
                r["base_after"].clone(),
                r["max_hp_after"].clone(),
                r["hp_after"].clone()
            ),
            (json!(50_000), json!(60_000), json!(700))
        );
        let before = b.whole();
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::MaxHp,
                    value: 100_000
                }
            )
            .unwrap_err(),
            "max HP cannot go above 99,999"
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // Break MP Limit: 9,999
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxMp,
                value: 5_000,
            },
        )
        .unwrap();
        assert_eq!(b.mem.read::<u32>(t + MAX_MP), 5_000);
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::MaxMp,
                    value: 10_000
                }
            )
            .unwrap_err(),
            "max MP cannot go above 9,999"
        );
        // the maximum is the most the current HP can be
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::Hp,
                value: 60_000,
            },
        )
        .unwrap();
        assert_eq!(b.mem.read::<u32>(t + HP), 60_000);
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetStat {
                    chr: 0,
                    stat: Stat::Hp,
                    value: 60_001
                }
            )
            .unwrap_err(),
            "HP cannot go above the maximum (60,000)"
        );
    }

    #[test]
    fn aeons_take_yunas_values() {
        let mut b = StatsBackend::new();
        let v = ply(8);
        assert_eq!(natural(&b.mem, 8), [23, 23, 23, 23, 23, 17, 23, 23, 50, 10]);
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 8,
                stat: Stat::MaxHp,
                value: 9_999,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (v + BONUS_HP, 0x00, 0xdd),
                (v + BONUS_HP + 1, 0x00, 0x26),
                (v + MAX_HP, 0x32, 0x0f), (v + MAX_HP + 1, 0x00, 0x27)
            ]
        );
        assert_eq!(
            (r["max_hp_after"].clone(), r["hp_after"].clone()),
            (json!(9_999), json!(50))
        );
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 8,
                stat: Stat::Strength,
                value: 100,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(v + BONUS_STAT, 0x00, 0x4d), (v + STAT, 0x17, 0x64)]
        );
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 8,
                stat: Stat::Luck,
                value: 40,
            },
        )
        .unwrap();
        assert_eq!(b.mem.read::<u8>(v + STAT + 5), 40);
        // refused, memory untouched: below what Yuna gives, and above the game's maximum
        let before = b.whole();
        for (stat, value, why) in [
            (
                Stat::MaxHp,
                49,
                "Valefor's max HP cannot go below 50: Yuna's stats give it",
            ),
            (Stat::Strength, 22,
                "Valefor's Strength cannot go below 23: Yuna's stats give it",
            ),
            (
                Stat::MaxHp,
                10_000,
                "max HP cannot go above 9,999 (99,999 with Break HP Limit equipped)",
            ),
        ] {
            assert_eq!(
                edit(
                    &mut b,
                    SaveEdit::SetStat {
                        chr: 8,
                        stat,
                        value
                    }
                )
                .unwrap_err(),
                why
            );
        }
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // raising Yuna's Strength raises what Valefor has before his own bonus
        let y = ply(1);
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 1,
                stat: Stat::Strength,
                value: 30,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(y + BONUS_STAT, 0x17, 0x1e), (y + STAT, 0x17, 0x1e)]
        );
        assert_eq!(natural(&b.mem, 8)[0], 30);
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetStat {
                chr: 8,
                stat: Stat::Strength,
                value: 110,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(v + BONUS_STAT, 0x4d, 0x50), (v + STAT, 0x64, 0x6e)]
        );
        // an aeon has no AP, S.Lv or Overdrive mode of its own; Seymour's record is never edited
        for (e, why) in [
            (
                SaveEdit::SetAp { chr: 8, ap: 5 },
                "Valefor is an aeon: aeons have no AP".to_string(),
            ),
            (
                SaveEdit::SetSlv { chr: 8, slv: 5 },
                "Valefor is an aeon: aeons have no S.Lv".to_string(),
            ),
            (
                SaveEdit::SetOverdriveCurrent { chr: 8, mode: 0 },
                "Valefor is an aeon: aeons have no Overdrive mode of their own".to_string(),
            ),
            (
                SaveEdit::SetKills { chr: 7, kills: 1 },
                REFUSE_SEYMOUR.to_string(),
            ),
            (
                SaveEdit::SetAp { chr: 7, ap: 5 },
                REFUSE_SEYMOUR.to_string(),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 7,
                    cmd: 0x3008,
                    learned: true,
                },
                REFUSE_SEYMOUR.to_string(),
            ),
        ] {
            assert_eq!(edit(&mut b, e).unwrap_err(), why);
        }
    }

    #[test]
    fn values_before_the_bonus_match_the_game() {
        for battles in [0u32, 29, 30, 89, 90, 660] {
            let mut b = StatsBackend::new();
            let m = &mut b.mem;
            // Yuna with high values, each aeon its own record and bonus
            m.write(ply(1) + BONUS_HP, 900u32);
            m.write(ply(1) + BONUS_MP, 300u32);
            m.write_bytes(ply(1) + BONUS_STAT, &[200, 150, 100, 120, 180, 60, 90, 110]);
            for i in 8..18u32 {
                let r = PLY_ROM_T + 0x20 + 0x40 * i;
                m.write(r + 0x18, u8::try_from(i % 3).unwrap());
                m.write(r + 0x19, u8::try_from(20 + 5 * (i - 8)).unwrap());
                m.write(r + 0x1a, u8::try_from(i % 4).unwrap());
                m.write(r + 0x1b, u8::try_from(10 + i - 8).unwrap());
                for (n, o) in [0x1c, 0x1e, 0x20, 0x22, 0x24, 0x26, 0x28]
                    .into_iter()
                    .enumerate()
                {
                    m.write(r + o, 1u8 << (n % 3));
                    m.write(r + o + 1, u8::try_from(10 * (n + 1)).unwrap());
                }
                let p = ply(u8::try_from(i).unwrap());
                m.write(p + BONUS_HP, 7 * i);
                m.write(p + BONUS_MP, 3 * i);
                m.write_bytes(p + BONUS_STAT, &[1, 2, 3, 4, 5, 6, 7, 8]);
            }
            ms_set_save_param(m, 1);
            m.write(BATTLE_COUNT.sym, battles);
            // the game's own routine stores `natural + bonus`, clamped its way: so the values before the bonus are
            // what it stored less the bonus, wherever no clamp was reached
            for i in 8..18u8 {
                let want = natural(m, i);
                ms_set_save_param(m, u32::from(i));
                let p = ply(i);
                assert_eq!(
                    m.read::<u32>(p + MAX_HP),
                    ms_check_range(want[8] + 7 * i32::from(i), 0, 9999).cast_unsigned(),
                    "aeon {i}, {battles} battles: max HP"
                );
                assert_eq!(
                    m.read::<u32>(p + MAX_MP),
                    ms_check_range(want[9] + 3 * i32::from(i), 0, 999).cast_unsigned(),
                    "aeon {i}, {battles} battles: max MP"
                );
                for k in 0..8u32 {
                    assert_eq!(
                        i32::from(m.read::<u8>(p + STAT + k)),
                        ms_check_range(want[usize::try_from(k).unwrap()] + i32::try_from(k).unwrap() + 1, i32::from(k != 6), 255),
                        "aeon {i}, {battles} battles: stat {k}"
                    );
                }
            }
            // a party member's are the game's `MsGetChrAbilityMap`
            for chr in 0..8u32 {
                ms_get_chr_ability_map(m, chr, SCRATCH);
                let mut want = [0i32; 10];
                for (k, w) in want.iter_mut().enumerate().take(8) {
                    *w = m.read(SCRATCH + 4 * u32::try_from(k).unwrap());
                }
                want[8] = m.read(SCRATCH + 0x20);
                want[9] = m.read(SCRATCH + 0x24);
                assert_eq!(natural(m, u8::try_from(chr).unwrap()), want, "member {chr}");
            }
        }
    }

    // ---- AP, S.Lv, kills -----------------------------------------------------------------------------------------

    #[test]
    fn ap_raises_through_the_game_and_never_levels_up() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        // 40 → 59: MsSaveAddAP adds to the AP and to the total
        let before = b.whole();
        let r = edit(&mut b, SaveEdit::SetAp { chr: 0, ap: 59 }).unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + TOTAL_AP, 0xf4, 0x07),
                (t + TOTAL_AP + 1, 0x01, 0x02),
                (t + AP, 0x28, 0x3b)
            ]
        );
        assert_eq!(
            (
                r["ap_after"].clone(),
                r["total_ap_after"].clone(),
                r["slv_after"].clone()
            ),
            (json!(59), json!(519), json!(3))
        );
        // 60 would reach S.Lv 4: refused, nothing changes
        let before = b.whole();
        for ap in [60, 999] {
            assert_eq!(
                edit(&mut b, SaveEdit::SetAp { chr: 0, ap }).unwrap_err(),
                format!("AP {ap} would reach the next S.Lv (at 60): set the S.Lv instead")
            );
        }
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // lowering writes the AP alone
        let before = b.whole();
        edit(&mut b, SaveEdit::SetAp { chr: 0, ap: 10 }).unwrap();
        assert_eq!(changed(&before, &b.whole()), vec![(t + AP, 0x3b, 0x0a)]);
        // the same AP again: nothing
        let before = b.whole();
        assert_eq!(
            edit(&mut b, SaveEdit::SetAp { chr: 0, ap: 10 }).unwrap()["changed"],
            false
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // at S.Lv 99 there is no next level: any AP up to the game's ceiling
        b.mem.write(t + SLV, 99u8);
        let before = b.whole();
        edit(&mut b, SaveEdit::SetAp { chr: 0, ap: 5_000 }).unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + TOTAL_AP, 0x07, 0x85),
                (t + TOTAL_AP + 1, 0x02, 0x15),
                (t + AP, 0x0a, 0x88),
                (t + AP + 1, 0x00, 0x13)
            ]
        );
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetAp {
                    chr: 0,
                    ap: 1_000_000_000
                }
            )
            .unwrap_err(),
            "AP cannot go above 999,999,999"
        );
        // a game that loses the write: refused, and the old value is written back
        let before = b.whole();
        b.loses_writes = true;
        assert_eq!(
            edit(&mut b, SaveEdit::SetAp { chr: 0, ap: 20 }).unwrap_err(),
            "the game did not take AP 20 for Tidus; the old value is back"
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
    }

    #[test]
    fn slv_is_one_byte_and_the_ap_must_not_pay_for_the_next_level() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        // 3 → 5: one byte; the next level now needs 80
        let before = b.whole();
        let r = edit(&mut b, SaveEdit::SetSlv { chr: 0, slv: 5 }).unwrap();
        assert_eq!(changed(&before, &b.whole()), vec![(t + SLV, 0x03, 0x05)]);
        assert_eq!(
            (
                r["slv_after"].clone(),
                r["next_ap"].clone(),
                r["ap"].clone()
            ),
            (json!(5), json!(80), json!(40))
        );
        // 5 → 3 is fine (the AP 40 is short of 60); 3 → 1 is not: the AP 40 already pays for S.Lv 2
        edit(&mut b, SaveEdit::SetSlv { chr: 0, slv: 3 }).unwrap();
        let before = b.whole();
        assert_eq!(
            edit(&mut b, SaveEdit::SetSlv { chr: 0, slv: 1 }).unwrap_err(),
            "AP 40 already pays for S.Lv 2 (needs 40): lower the AP first"
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // lower the AP first, then the S.Lv
        edit(&mut b, SaveEdit::SetAp { chr: 0, ap: 10 }).unwrap();
        edit(&mut b, SaveEdit::SetSlv { chr: 0, slv: 0 }).unwrap();
        assert_eq!(b.mem.read::<u8>(t + SLV), 0);
        // 99 is the most; at 99 no AP is too much
        let before = b.whole();
        assert_eq!(
            edit(&mut b, SaveEdit::SetSlv { chr: 0, slv: 100 }).unwrap_err(),
            "S.Lv cannot go above 99"
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        edit(&mut b, SaveEdit::SetSlv { chr: 0, slv: 99 }).unwrap();
        edit(
            &mut b,
            SaveEdit::SetAp {
                chr: 0,
                ap: 999_999,
            },
        )
        .unwrap();
        assert_eq!(b.mem.read::<u8>(t + SLV), 99);
        // a game that loses the write
        let mut c = StatsBackend::new();
        let before = c.whole();
        c.loses_writes = true;
        assert_eq!(
            edit(&mut c, SaveEdit::SetSlv { chr: 0, slv: 5 }).unwrap_err(),
            "the game did not take S.Lv 5 for Tidus; the old value is back"
        );
        assert_eq!(changed(&before, &c.whole()), vec![]);
    }

    #[test]
    fn kills_are_one_counter() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetKills {
                chr: 0,
                kills: 99_999_999,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + KILLS, 0x06, 0xff),
                (t + KILLS + 1, 0x00, 0xe0),
                (t + KILLS + 2, 0x00, 0xf5),
                (t + KILLS + 3, 0x00, 0x05)
            ]
        );
        assert_eq!(
            (r["kills_before"].clone(), r["kills_after"].clone()),
            (json!(6), json!(99_999_999))
        );
        // an aeon's too; the same count again changes nothing
        let v = ply(8);
        edit(&mut b, SaveEdit::SetKills { chr: 8, kills: 3 }).unwrap();
        assert_eq!(b.mem.read::<u32>(v + KILLS), 3);
        b.mem.write(ply(6) + PLY_FLAGS, 0u8); // Rikku has not joined
        let before = b.whole();
        assert_eq!(
            edit(&mut b, SaveEdit::SetKills { chr: 8, kills: 3 }).unwrap()["changed"],
            false
        );
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetKills {
                    chr: 0,
                    kills: 100_000_000 }).unwrap_err(), "kills cannot go above 99,999,999");
        assert_eq!(
            edit(&mut b, SaveEdit::SetKills { chr: 6, kills: 1 }).unwrap_err(),
            "Rikku has not joined the party yet"
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
    }

    // ---- Overdrive modes -----------------------------------------------------------------------------------------

    #[test]
    fn overdrive_modes_are_learned_and_forgotten_the_games_way() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        // learning mode 0 (ten events): its bit, and its counter at 0
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetOverdriveMode {
                chr: 0,
                mode: 0,
                learned: true,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + LIMIT_COUNT, 0xff, 0x00),
                (t + LIMIT_COUNT + 1, 0xff, 0x00),
                (t + LIMIT_OBTAINED, 0x04, 0x05)
            ]
        );
        assert_eq!(
            (r["modes_before"].clone(), r["modes_after"].clone()),
            (json!(4), json!(5))
        );
        // mode 3 is eight events short: learned the same way
        edit(
            &mut b,
            SaveEdit::SetOverdriveMode {
                chr: 0,
                mode: 3,
                learned: true,
            },
        )
        .unwrap();
        assert_eq!(
            (
                b.mem.read::<u32>(t + LIMIT_OBTAINED),
                b.mem.read::<u16>(t + LIMIT_COUNT + 6)
            ),
            (0b1101, 0)
        );
        // forgetting puts the counter back to the full need
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetOverdriveMode {
                chr: 0,
                mode: 3,
                learned: false,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + LIMIT_COUNT + 6, 0x00, 0x14),
                (t + LIMIT_OBTAINED, 0x0d, 0x05)
            ]
        );
        // refused, memory untouched: the mode in use, one the game never gives, one not learned
        let before = b.whole();
        for (e, why) in [
            (
                SaveEdit::SetOverdriveMode {
                    chr: 0,
                    mode: 2,
                    learned: false,
                },
                "Tidus is using Overdrive mode 2: switch first".to_string(),
            ),
            (
                SaveEdit::SetOverdriveMode {
                    chr: 0,
                    mode: 1,
                    learned: true,
                },
                "Tidus never learns Overdrive mode 1".to_string(),
            ),
            (
                SaveEdit::SetOverdriveMode {
                    chr: 0,
                    mode: 17,
                    learned: true,
                },
                "Overdrive modes are 0..=16".to_string(),
            ),
            (
                SaveEdit::SetOverdriveCurrent { chr: 0, mode: 5 },
                "Tidus has not learned Overdrive mode 5".to_string(),
            ),
            (
                SaveEdit::SetOverdriveCurrent { chr: 0, mode: 17 },
                "Overdrive modes are 0..=16".to_string(),
            ),
        ] {
            assert_eq!(edit(&mut b, e).unwrap_err(), why);
        }
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // the same state again changes nothing
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetOverdriveMode {
                    chr: 0,
                    mode: 2,
                    learned: true
                }
            )
            .unwrap()["changed"],
            false
        );
        // switching the mode in use is one byte
        let before = b.whole();
        edit(&mut b, SaveEdit::SetOverdriveCurrent { chr: 0, mode: 0 }).unwrap();
        assert_eq!(changed(&before, &b.whole()), vec![(t + MODE, 0x02, 0x00)]);
        // the one the character starts with stays; another learned one can go, back to its full need
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetOverdriveMode {
                    chr: 0,
                    mode: 2,
                    learned: false
                }
            )
            .unwrap_err(),
            "Tidus starts with Overdrive mode 2"
        );
        assert_eq!(edit(&mut b, SaveEdit::SetOverdriveMode { chr: 0, mode: 0, learned: false }).unwrap_err(), "Tidus is using Overdrive mode 0: switch first");
        edit(&mut b, SaveEdit::SetOverdriveCurrent { chr: 0, mode: 2 }).unwrap();
        let before = b.whole();
        edit(&mut b, SaveEdit::SetOverdriveMode { chr: 0, mode: 0, learned: false }).unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![
                (t + LIMIT_COUNT, 0x00, 0x0a),
                (t + LIMIT_OBTAINED, 0x05, 0x04)
            ]
        );
        // the last learned mode stays: Auron learns mode 5 (fifteen events) and cannot unlearn it again
        let a = ply(2);
        b.thresholds[2] = Some([
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            15,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
            u16::MAX,
        ]);
        edit(
            &mut b,
            SaveEdit::SetOverdriveMode {
                chr: 2,
                mode: 5,
                learned: true,
            },
        )
        .unwrap();
        assert_eq!(
            (
                b.mem.read::<u32>(a + LIMIT_OBTAINED),
                b.mem.read::<u16>(a + LIMIT_COUNT + 10)
            ),
            (1 << 5, 0)
        );
        let before = b.whole();
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetOverdriveMode {
                    chr: 2,
                    mode: 5,
                    learned: false
                }
            )
            .unwrap_err(),
            "the last Overdrive mode stays"
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // a game that loses the write
        let mut c = StatsBackend::new();
        let before = c.whole();
        c.loses_writes = true;
        assert_eq!(
            edit(
                &mut c,
                SaveEdit::SetOverdriveMode {
                    chr: 0,
                    mode: 0,
                    learned: true
                }
            )
            .unwrap_err(),
            "the game did not take Overdrive mode 0 for Tidus; the old state is back"
        );
        assert_eq!(changed(&before, &c.whole()), vec![]);
    }

    // ---- learned abilities ---------------------------------------------------------------------------------------

    #[test]
    fn learned_abilities_follow_the_games_lists() {
        let mut b = StatsBackend::new();
        let t = ply(0);
        // Tidus learns 0x300b (skill tab): bit 11 of his first word
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetLearned {
                chr: 0,
                cmd: 0x300b,
                learned: true,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(t + LEARNED + 1, 0x07, 0x0f)]
        );
        assert_eq!(
            (r["tab"].clone(), r["learned_in_tab"].clone()),
            (json!("skill"), json!(4))
        );
        // and a white spell, which the game never offers him
        edit(
            &mut b,
            SaveEdit::SetLearned {
                chr: 0,
                cmd: 0x302b,
                learned: true,
            },
        )
        .unwrap();
        assert_eq!(b.mem.read::<u16>(t + LEARNED + 4), 1 << 11);
        // forgetting 0x3009 clears its bit; the same again changes nothing
        let before = b.whole();
        edit(
            &mut b,
            SaveEdit::SetLearned {
                chr: 0,
                cmd: 0x3009,
                learned: false,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(t + LEARNED + 1, 0x0f, 0x0d)]
        );
        let before = b.whole();
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x3009,
                    learned: false
                }
            )
            .unwrap()["changed"],
            false
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // refused, memory untouched: what he starts with, what the grid teaches, an Overdrive, the last one in a
        // tab, a command in no tab of his, a character who has not joined
        edit(
            &mut b,
            SaveEdit::SetLearned {
                chr: 0,
                cmd: 0x300c,
                learned: true,
            },
        )
        .unwrap();
        edit(
            &mut b,
            SaveEdit::SetLearned {
                chr: 0,
                cmd: 0x3016,
                learned: true,
            },
        )
        .unwrap();
        b.mem.write(ply(6) + PLY_FLAGS, 0u8);
        let before = b.whole();
        for (e, why) in [
            (
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x3008,
                    learned: false,
                },
                format!("Tidus cannot forget 0x3008: {REFUSE_STARTING}"),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x300a,
                    learned: false,
                },
                format!("Tidus cannot forget 0x300a: {REFUSE_GRID}"),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x300c,
                    learned: false,
                },
                format!("Tidus cannot forget 0x300c: {REFUSE_OVERDRIVE}"),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x3016,
                    learned: false,
                },
                format!("Tidus cannot forget 0x3016: {REFUSE_LAST_IN_TAB}"),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x3078,
                    learned: true,
                },
                "0x3078 is not on Tidus's Abilities page".to_string(),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x3060,
                    learned: true,
                },
                "0x3060 is not on Tidus's Abilities page".to_string(),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 6,
                    cmd: 0x302b,
                    learned: true,
                },
                "Rikku has not joined the party yet".to_string(),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 7,
                    cmd: 0x3008,
                    learned: true,
                },
                REFUSE_SEYMOUR.to_string(),
            ),
        ] {
            assert_eq!(edit(&mut b, e).unwrap_err(), why);
        }
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // without the game's starting data nothing is forgotten
        b.start[0] = None;
        assert_eq!(
            edit(
                &mut b,
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x300b,
                    learned: false
                }
            )
            .unwrap_err(),
            format!("Tidus cannot forget 0x300b: {REFUSE_NO_START_DATA}")
        );
        assert_eq!(changed(&before, &b.whole()), vec![]);
        // a game that loses the write
        let mut c = StatsBackend::new();
        let before = c.whole();
        c.loses_writes = true;
        assert_eq!(
            edit(
                &mut c,
                SaveEdit::SetLearned {
                    chr: 0,
                    cmd: 0x300b,
                    learned: true
                }
            )
            .unwrap_err(),
            "the game did not teach 0x300b for Tidus; the old state is back"
        );
        assert_eq!(changed(&before, &c.whole()), vec![]);
        // an aeon: the Aeons page's lists, and the same rules
        let v = ply(8);
        let before = b.whole();
        let r = edit(
            &mut b,
            SaveEdit::SetLearned {
                chr: 8,
                cmd: 0x3008,
                learned: true,
            },
        )
        .unwrap();
        assert_eq!(
            changed(&before, &b.whole()),
            vec![(v + LEARNED + 1, 0x00, 0x01)]
        );
        assert_eq!(
            (r["tab"].clone(), r["learned_in_tab"].clone()),
            (json!("skill"), json!(3))
        );
        edit(
            &mut b,
            SaveEdit::SetLearned {
                chr: 8,
                cmd: 0x3007,
                learned: false,
            },
        )
        .unwrap();
        assert_eq!(b.mem.read::<u16>(v + LEARNED), 1 << 6 | 1 << 8);
        for (e, why) in [
            (
                SaveEdit::SetLearned {
                    chr: 8,
                    cmd: 0x3006,
                    learned: false,
                },
                format!("Valefor cannot forget 0x3006: {REFUSE_STARTING}"),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 8,
                    cmd: 0x3041,
                    learned: false,
                },
                format!("Valefor cannot forget 0x3041: {REFUSE_STARTING}"),
            ),
            (
                SaveEdit::SetLearned {
                    chr: 8,
                    cmd: 0x3016,
                    learned: true,
                },
                "0x3016 is not on Valefor's Abilities page".to_string(),
            ),
        ] {
            assert_eq!(edit(&mut b, e).unwrap_err(), why);
        }
    }

    #[test]
    fn abilities_section_lists_the_games_tabs() {
        let mut b = StatsBackend::new();
        let out = abilities_json(&mut OfBackend(&mut b), 0).unwrap();
        let tabs = out["tabs"].as_array().unwrap();
        assert_eq!(
            tabs.iter()
                .map(|t| t["tab"].as_str().unwrap())
                .collect::<Vec<_>>(),
            ["skill", "special", "black", "white"]
        );
        assert_eq!(sizes(&out), [22, 22, 19, 22]);
        assert_eq!(
            (
                tabs[0]["learned"].clone(),
                out["name"].clone(),
                out["aeon"].clone()
            ),
            (json!(3), json!("Tidus"), json!(false))
        );
        let skill = tabs[0]["abilities"].as_array().unwrap();
        let row = |i: usize| skill[i].clone();
        let r = row(0);
        assert_eq!(
            (
                r["cmd"].clone(),
                r["learned"].clone(),
                r["starting"].clone(),
                r["grid"].clone(),
                r["can_forget"].clone(),
                r["refuse"].clone()
            ),
            (
                json!(0x3008),
                json!(true),
                json!(true),
                json!(false),
                json!(false),
                json!(REFUSE_STARTING)
            )
        );
        let r = row(1);
        assert_eq!(
            (
                r["cmd"].clone(),
                r["learned"].clone(),
                r["starting"].clone(),
                r["can_forget"].clone(),
                r["refuse"].clone()
            ),
            (
                json!(0x3009),
                json!(true),
                json!(false),
                json!(true),
                json!(null)
            )
        );
        let r = row(2);
        assert_eq!(
            (
                r["grid"].clone(),
                r["can_forget"].clone(),
                r["refuse"].clone()
            ),
            (json!(true), json!(false), json!(REFUSE_GRID))
        );
        let r = row(3);
        assert_eq!(
            (
                r["cmd"].clone(),
                r["learned"].clone(),
                r["can_forget"].clone()
            ),
            (json!(0x300c), json!(false), json!(true))
        );
        // an aeon's tabs are the Aeons page's lists
        let out = abilities_json(&mut OfBackend(&mut b), 8).unwrap();
        assert_eq!(sizes(&out), [19, 9, 19, 22]);
        assert_eq!(
            (
                out["tabs"][0]["learned"].clone(),
                out["tabs"][2]["learned"].clone(),
                out["tabs"][0]["abilities"][8]["starting"].clone()
            ),
            (json!(2), json!(1), json!(true))
        );
        // the read-only path lists the same
        let out = read_section(&MemSrc(&b.mem), "abilities:0")
            .unwrap()
            .unwrap();
        assert_eq!(sizes(&out), [22, 22, 19, 22]);
        assert_eq!(
            (
                out["tabs"][0]["learned"].clone(),
                out["tabs"][0]["abilities"][1]["learned"].clone()
            ),
            (json!(3), json!(true))
        );
        assert_eq!(
            read_section(&MemSrc(&b.mem), "abilities:18"),
            Err("unknown save editor section 'abilities:18'".to_string())
        );
    }

    #[test]
    fn a_record_the_game_worked_out_keeps_its_edits_through_the_load() {
        // A record the game writes is what MsSetSaveParam works out for it, and an edit leaves it so. The menus' load
        // path (eiAbmParaGet) rebuilds the sphere grid's totals and ends with MsSetSaveParam for all eighteen
        // characters: after an in-game save and load every edit holds the value it was asked for.
        let mut b = StatsBackend::new();
        wear_break_weapon(&mut b);
        let t = ply(0);
        let mut with_gear = Vec::new();
        for (chr, stat, value) in [
            (0u8, Stat::Strength, 9),
            (0, Stat::MaxHp, 800),
            (1, Stat::Magic, 40),
            (8, Stat::Strength, 60),
        ] {
            let out = edit(&mut b, SaveEdit::SetStat { chr, stat, value }).unwrap();
            assert_eq!(out["base_after"], json!(value), "{stat:?} of character {chr}");
            with_gear.push(out["value_after"].clone());
        }
        for e in [
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::Hp,
                value: 700,
            },
            SaveEdit::SetAp { chr: 0, ap: 50 },
            SaveEdit::SetSlv { chr: 0, slv: 4 },
            SaveEdit::SetKills { chr: 8, kills: 9 },
            SaveEdit::SetOverdriveMode {
                chr: 0,
                mode: 0,
                learned: true,
            },
            SaveEdit::SetLearned {
                chr: 0,
                cmd: 0x300b,
                learned: true,
            },
        ] {
            edit(&mut b, e).unwrap();
        }
        let saved = b.whole();
        for chr in 0..18u32 {
            ms_set_save_param(&mut b.mem, chr);
        }
        // Everything is as the edits left it, but the aeons no edit named: their values are Yuna's, so her new Magic
        // reaches them here, as it does at every battle's end (Valefor's record was worked out by her own edit).
        let mut followed = Vec::new();
        for chr in 9u8..18 {
            followed.push((ply(chr) + STAT + 2, 23, 40));
        }
        assert_eq!(changed(&saved, &b.whole()), followed);
        assert_eq!(json!(b.mem.read::<u8>(t + STAT)), with_gear[0]);
        assert_eq!(json!(b.mem.read::<u8>(ply(8) + STAT)), with_gear[3]);
        assert_eq!(json!(b.mem.read::<u32>(t + HP)), json!(700));

        // The other side: the record was read with the sphere grid's totals missing, as a developer save was after
        // the developers' loader at boot before lane B490 rebuilt them (save 108: Strength 55 held where 15 was read
        // before gear). The edit moves what is held; an in-game load puts the totals back before the game's routine
        // runs, and nothing changes: the value before gear is what was asked for, on top of the grid's.
        let mut c = StatsBackend::new();
        let g = curator::ABILITY_MAP;
        let first = (g - BASE) as usize;
        let grid = c.mem.bytes[first..first + 0xe0].to_vec();
        let t = ply(0);
        // Tidus with a Strength bonus of his own (3) under the grid's 5, as a character of a real save has
        c.mem.write(t + BONUS_STAT, 3u8);
        ms_set_save_param(&mut c.mem, 0);
        c.mem.write_bytes(g, &[0u8; 0xe0]);
        assert_eq!((c.mem.read::<u8>(t + STAT), c.mem.read::<u32>(t + MAX_HP)), (8, 700));
        let out = edit(&mut c, SaveEdit::SetStat { chr: 0, stat: Stat::Strength, value: 6 }).unwrap();
        assert_eq!((out["base_before"].clone(), out["base_after"].clone()), (json!(3), json!(6)));
        let out = edit(&mut c, SaveEdit::SetStat { chr: 0, stat: Stat::MaxHp, value: 620 }).unwrap();
        assert_eq!((out["base_before"].clone(), out["base_after"].clone()), (json!(200), json!(620)));
        assert_eq!(
            (
                c.mem.read::<u8>(t + STAT),
                c.mem.read::<u32>(t + MAX_HP),
                c.mem.read::<u8>(t + BONUS_STAT),
                c.mem.read::<u32>(t + BONUS_HP)
            ),
            (11, 1_120, 6, 620)
        );
        // the load: the totals back, then the game's routine for every character
        c.mem.write_bytes(g, &grid);
        let saved = c.whole();
        for chr in 0..18u32 {
            ms_set_save_param(&mut c.mem, chr);
        }
        assert_eq!(
            changed(&saved, &c.whole()),
            vec![],
            "the load finds the record already what it works out"
        );
    }

    #[test]
    fn edits_parse_and_refuse_bad_values() {
        let p = |text: &str| parse_edit(&j(text));
        assert_eq!(
            p("{'op':'set_stat','chr':0,'stat':'max_hp','value':9999}").unwrap(),
            SaveEdit::SetStat {
                chr: 0,
                stat: Stat::MaxHp,
                value: 9999
            }
        );
        assert_eq!(
            p("{'op':'set_ap','chr':6,'value':5000}").unwrap(),
            SaveEdit::SetAp { chr: 6, ap: 5000 }
        );
        assert_eq!(
            p("{'op':'set_slv','chr':1,'value':99}").unwrap(),
            SaveEdit::SetSlv { chr: 1, slv: 99 }
        );
        assert_eq!(
            p("{'op':'set_kills','chr':17,'value':12}").unwrap(),
            SaveEdit::SetKills { chr: 17, kills: 12 }
        );
        assert_eq!(
            p("{'op':'set_overdrive_mode','chr':0,'mode':3,'learned':true}").unwrap(),
            SaveEdit::SetOverdriveMode {
                chr: 0,
                mode: 3,
                learned: true
            }
        );
        assert_eq!(
            p("{'op':'set_overdrive_current','chr':0,'mode':3}").unwrap(),
            SaveEdit::SetOverdriveCurrent { chr: 0, mode: 3 }
        );
        assert_eq!(
            p("{'op':'set_learned','chr':8,'cmd':12296,'learned':false}").unwrap(),
            SaveEdit::SetLearned {
                chr: 8,
                cmd: 0x3008,
                learned: false
            }
        );
        for bad in [
            "{'op':'set_stat','chr':18,'stat':'hp','value':1}",
            "{'op':'set_stat','chr':-1,'stat':'hp','value':1}",
            "{'op':'set_stat','chr':0,'stat':'bogus','value':1}",
            "{'op':'set_stat','chr':0,'stat':'hp'}",
            "{'op':'set_stat','chr':0,'stat':'hp','value':-1}",
            "{'op':'set_ap','chr':0,'value':1000000000}",
            "{'op':'set_slv','chr':0,'value':100}",
            "{'op':'set_kills','chr':0,'value':100000000}",
            "{'op':'set_overdrive_mode','chr':0,'mode':17,'learned':true}",
            "{'op':'set_overdrive_mode','chr':0,'mode':3,'learned':'yes'}",
            "{'op':'set_overdrive_current','chr':0}",
            "{'op':'set_learned','chr':0,'cmd':12288,'learned':1}",
            "{'op':'set_learned','chr':0,'cmd':65536,'learned':true}",
        ] {
            assert!(p(bad).is_err(), "{bad}");
        }
    }

    // ---- the shipped data ----------------------------------------------------------------------------------------

    #[test]
    fn shipped_lists_starting_words_and_counters() {
        let Some(dir) = crate::test_support::game_dir(
            "save_editor::stats::shipped_lists_starting_words_and_counters",
        ) else {
            return;
        };
        let importer = ffx_import::Importer::open(&dir).expect("open game archive");
        let bytes = [
            "ffx_ps2/ffx/master/jppc/battle/kernel/st_number.bin",
            "ffx_ps2/ffx/master/new_uspc/battle/kernel/st_number.bin",
        ]
        .into_iter()
        .find_map(|path| importer.read(path).ok())
        .expect("read st_number.bin");
        let table = ffx_kernel::Table::parse(&bytes).expect("parse st_number.bin");
        // the walk from the game's own `MsMenuStatusNum(0, 0)` is the table's records, up to the `0xff` one
        let mut mem = VecMem::new(BASE, LEN);
        mem.write_bytes(STATUS_T, &bytes);
        mem.write(STATUS_ROM.sym, STATUS_T);
        let src = MemSrc(&mem);
        let mut overlay = Overlay::new(&src);
        let mut at = ms_menu_status_num(&mut overlay, 0, 0);
        assert_ne!(at, 0, "the game finds st_number");
        let mut mine = Vec::new();
        while mine.len() < usize::try_from(MAX_STATUS_RECORDS).unwrap() {
            let kind = overlay.p8(at);
            if kind == STATUS_END {
                break;
            }
            mine.push(StatusEntry {
                kind,
                sub: overlay.p8(at + 1),
                cmd: overlay.p16(at + 2),
            });
            at += 4;
        }
        let mut theirs = Vec::new();
        for id in table.ids() {
            let Some(rec) = table.record(id) else {
                continue;
            };
            if rec.len() < 4 {
                continue;
            }
            if rec[0] == STATUS_END {
                break;
            }
            theirs.push(StatusEntry {
                kind: rec[0],
                sub: rec[1],
                cmd: u16::from_le_bytes([rec[2], rec[3]]),
            });
        }
        assert_eq!(mine, theirs);
        assert!(mine.len() >= 300, "{} records", mine.len());
        // the party's Abilities page and the Aeons page, as the game lists them
        let mut b = StatsBackend::new();
        b.mem.write_bytes(STATUS_T, &bytes);
        for (chr, want) in [
            (0u8, [22, 22, 19, 22]),
            (6, [22, 22, 19, 22]),
            (8, [19, 9, 19, 22]),
            (17, [19, 9, 19, 22]),
        ] {
            let out = abilities_json(&mut OfBackend(&mut b), chr).unwrap();
            assert_eq!(sizes(&out), want, "character {chr}");
            let page: Vec<u16> = out["tabs"]
                .as_array()
                .unwrap()
                .iter()
                .flat_map(|t| {
                    t["abilities"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .map(|r| u16::try_from(r["cmd"].as_u64().unwrap()).unwrap())
                })
                .collect();
            let mut unique = page.clone();
            unique.sort_unstable();
            unique.dedup();
            assert_eq!(
                unique.len(),
                page.len(),
                "character {chr}: no command in two tabs"
            );
        }
        // every character's starting words are known; each party member can learn at least two more Overdrive
        // modes, and comes with one
        for chr in 0..18u8 {
            assert!(importer.ply_save_learned(chr).is_some(), "character {chr}");
        }
        for chr in 0..7u8 {
            let need = importer
                .ply_save_limit_thresholds("us", chr)
                .expect("ply_save record");
            let learnable: Vec<u16> = need.into_iter().filter(|&n| n != u16::MAX).collect();
            assert!(learnable.len() >= 2, "member {chr}");
            assert!(need.contains(&0), "member {chr} comes with a mode");
        }
    }

    #[test]
    fn developer_saves_keep_the_rules() {
        let Some(dir) =
            crate::test_support::game_dir("save_editor::stats::developer_saves_keep_the_rules")
        else {
            return;
        };
        let importer = ffx_import::Importer::open(&dir).expect("open game archive");
        let mut checked = 0u32;
        for n in 1..=40 {
            let Ok(bytes) = importer.read(&format!("ffx_data/gamedata/ps3data/savesforviewer/{n}"))
            else {
                continue;
            };
            checked += 1;
            for chr in 0..18u32 {
                let p = usize::try_from(0x40 + 0x55cc + 0x94 * chr).unwrap();
                let Some(record) = bytes.get(p..p + 0x94) else {
                    continue;
                };
                let u32_at = |o: usize| {
                    u32::from_le_bytes([record[o], record[o + 1], record[o + 2], record[o + 3]])
                };
                let u16_at = |o: usize| u16::from_le_bytes([record[o], record[o + 1]]);
                let (hp, mp, max_hp, max_mp) =
                    (u32_at(0x1c), u32_at(0x20), u32_at(0x24), u32_at(0x28));
                let flags = u16_at(0x4c);
                assert!(
                    hp <= max_hp && mp <= max_mp,
                    "save {n}, character {chr}: HP {hp}/{max_hp}, MP {mp}/{max_mp}"
                );
                assert!(
                    max_hp <= HP_MAX_BREAK && (max_hp <= HP_MAX || flags & BREAK_HP_LIMIT != 0),
                    "save {n}, character {chr}: max HP {max_hp}"
                );
                assert!(
                    max_mp <= MP_MAX_BREAK && (max_mp <= MP_MAX || flags & BREAK_MP_LIMIT != 0),
                    "save {n}, character {chr}: max MP {max_mp}"
                );
                assert!(
                    record[0x3b] <= SLV_MAX,
                    "save {n}, character {chr}: S.Lv {}",
                    record[0x3b]
                );
                assert!(
                    u32_at(0x18) <= u32_at(0x14),
                    "save {n}, character {chr}: AP above the total"
                );
                if chr < u32::from(PARTY_MEMBERS) {
                    // `+0x3c` is no floor for the S.Lv: save 1 has Yuna at S.Lv 0 with 2 there (review, B484).
                    let (mode, modes) = (record[0x38], u32_at(0x88));
                    assert!(
                        mode < MODE_COUNT && modes >> mode & 1 != 0,
                        "save {n}, character {chr}: Overdrive mode {mode} of {modes:#x}"
                    );
                }
            }
        }
        assert!(checked >= 2, "developer saves readable: {checked}");
    }
}
