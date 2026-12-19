// SPDX-License-Identifier: MIT OR Apache-2.0

//! What FFXU's battle UI needs beyond the game-state API's snapshot (lane
//! B10): the turn order as the game's own CTB window computes it, who is
//! acting on whom, the battlers' names, what the results screen counts
//! toward, the gear its exchange lists, and (lane B21) the open command
//! list as the game lays it out: its columns, its cells and whether each
//! can be used, with the count the game draws in it.
//!
//! The snapshot's schema is ffx-rust's, so this is read beside it: an
//! observer runs on the game's main thread at each update's boundary, reads
//! the game's memory and keeps the newest [`View`]; Unity's main thread
//! copies its encoding ([`encode`]).
//!
//! The turn order is `MsGetCTBlist` (`0x0079a200`, ffx-rust's
//! `ffx_battle::turn`): the game's CTB window (`TOBtlCtrlCtbWindow`) asks it
//! for the next turns each frame its command window runs. The port is run
//! here against a copy-on-write [`Overlay`] of the game's memory, so nothing
//! it writes (its list at `0x0112aa00`, the order work, the actors' preview
//! fields) reaches the game. It is run twice while a menu command is set
//! (`MsSetMenuCommand`): once without the command (the order as it stands)
//! and once with it (the game's preview: the chooser's next turn after this
//! action, and its targets' delay, haste and slow).
//!
//! Addresses are `FFX.exe`'s (ffx-rust's `symbols/ffx.sym`,
//! docs/formats/battle.md "The battle actor").

use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::misc::bridge::{MENU_COMMAND, MENU_COMMAND_SET};
use ffx_battle::state::bridge::{COMMAND_CUE, COMMAND_CUE_COUNT, CUE_SIZE, PAD_ORIENTATION, STATUS};
use ffx_battle::turn::bridge::{CTB_FRAME, ms_get_ctb_list};
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

/// Battle actors (`MsGetChr`'s first table) and the first monster.
pub const ACTORS: u32 = 0x1f;
pub const FIRST_MONSTER: u32 = 0x14;
/// Turns `MsGetCTBlist` gives.
pub const TURNS: usize = 0x20;
/// Characters with AP (`g_TkBtlEndResults`).
pub const CHARACTERS: u32 = 18;
/// The most bytes of a name kept (`MsSetRamChr` copies 0x28 for a monster).
pub const NAME_BYTES: usize = 40;

/// `g_KernelCtbBase` (`MsGetRomCTBbase`): 0 before the kernel tables load.
const CTB_BASE: u32 = 0x0112_a94c;
/// The field characters (`g_ChrArray`, 0x880 bytes each) and their count.
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const CHR_SIZE: u32 = 0x880;
/// The CTB window: hidden (`0x0133d6e0` is 1) and its highlighted actors
/// (`TOBtlCtrlCtbWindow`'s mask).
const CTB_HIDDEN: u32 = 0x0133_d6e0;
const CTB_WINDOW_MASK: u32 = 0x0134_0470;
/// The game's own CTB window (`TOBtlCtrlCtbWindow`): pointers to its 16 shown
/// rows (0x18 bytes: `+0` in use, `+1` the actor, `i32 +8` the ticks it
/// settles on). What the game itself lists, for checking the bar against.
const CTB_WINDOW_SLOTS: u32 = 0x0134_0478;
pub const WINDOW_ROWS: usize = 16;
/// `g_PlySave` (0x94 bytes a character): `+0x18` AP toward the next sphere
/// level, `+0x3b` levels available, `+0x3c` levels spent.
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
/// The results screen (`TkBtlEndInit`, docs/formats/menu.md "Battle end"):
/// it runs while the main mask has its bit; when the spoils don't fit
/// (`0x0186a184`) it lists the gear held for an exchange, `u16` IDs
/// (`MsGetSaveWeaponList`) at the pointer in `0x025cc580`, `0x0186a188` of
/// them.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const MENU_BATTLE_END: u32 = 0x2_0000;
const END_GEAR_FULL: u32 = 0x0186_a184;
const END_GEAR_COUNT: u32 = 0x0186_a188;
const END_GEAR_LIST: u32 = 0x025c_c580;
/// The most rows kept: every equipment slot.
pub const GEAR_ROWS: u32 = 200;
/// The save's menu flags: bit 3 names in kana (`MsGetSaveConfigHiragana`).
const SAVE_MENU: u32 = 0x0113_079c;
/// Under water (lane R8): the battle's flag (`MsBattleWater`, `g_BtlUnderwater`
/// `i8`, the formation's byte 3), the field's (`g_AtelInWater` `i8`, kept by
/// `AtelUpdateWaterStatus`: the map's flag outside battles, or the camera below
/// ctrl work 0's water level) and the save event's two water bytes (`g_SaveData`
/// `+0x28` in water, set by `Atel_SetEventWaterFlag`; `+0x29` the map's flag).
const BTL_UNDERWATER: u32 = 0x0112_c9ce;
const ATEL_IN_WATER: u32 = 0x0132_6b83;
const SAVE_EVENT: u32 = 0x0112_ca90;
/// [`View::water`]'s bits.
pub const WATER_BATTLE: u8 = 1;
pub const WATER_FIELD: u8 = 2;
pub const WATER_EVENT: u8 = 4;
pub const WATER_MAP: u8 = 8;
/// Party swap availability for the choosing actor (lane B85, header byte 51:
/// `0x80 | code`), read from `MsGetSaveChrSummon` and `TOCheckBtlCommandUse(actor, 0x3002)`
/// (the game's `TOBtlGetMainPad` / `TOBtlGetSidePad` check).
pub const SWAP_ALLOWED: u8 = 0;
pub const SWAP_NO_RESERVE: u8 = 1;
pub const SWAP_FORBIDDEN: u8 = 2;
pub const SWAP_AEON_ACTIVE: u8 = 3;
pub const SWAP_UNAVAILABLE: u8 = 4;
/// Most reserve party members (characters 0..8) and statuses kept per reserve member.
pub const MAX_RESERVE: usize = 8;
pub const MAX_RESERVE_STATUSES: usize = 8;
/// The command window's level (`g_BtlActionDepth`, `i8`: -1 none) and its
/// records (`0x0133c950`, 0xf0 bytes each; ffx-rust's `tolib`
/// `to_btl_set_window_layout`, `dpad_move`, `cmdwin`): `+2` the kind byte
/// (1: the target pick), `+8` the actor, `+0x20` the list, `+0x28` the
/// row's part count and from `+0x2c` its part pairs (the kind in the second
/// byte), `+0x2a` 1 to draw zero counts, `+0x38` the columns, `+0x3a` the
/// rows shown, `+0x40` the first entry shown, `+0x42` the cursor, `+0x44`
/// the entries.
const BTL_ACTION_DEPTH: u32 = 0x023c_c092;
const BTL_LEVELS: u32 = 0x0133_c950;
const BTL_LEVEL: u32 = 0xf0;
/// The target window's lists (`TOBtlMakeTargetTargetBit`, `ffx_system::tolib`,
/// lane B92): group mode (`0x0133_d0e0`: 0 single/ordered, 1 group, 2 whole
/// side, 3 self), party count (`u16 0x0133_d17c`, <= 20) + masks
/// (`[u32; 20]` at `0x0133_d180`), monster count (`u16 0x0133_d1d0`, <= 8) +
/// masks (`[u32; 8]` at `0x0133_d1d4`).
const TARGET_MODE: u32 = 0x0133_d0e0;
const TARGET_PARTY_COUNT: u32 = 0x0133_d17c;
const TARGET_PARTY_LIST: u32 = 0x0133_d180;
const TARGET_MONSTER_COUNT: u32 = 0x0133_d1d0;
const TARGET_MONSTER_LIST: u32 = 0x0133_d1d4;
pub const MAX_PARTY_TARGETS: usize = 20;
pub const MAX_MONSTER_TARGETS: usize = 8;
/// The most cells kept (the weapon lists' 200).
pub const LIST_CELLS: usize = 200;
/// Where the command checks keep their locals (beside [`FRAME_AT`]'s).
const CHECK_FRAME: u32 = FRAME_AT + 0x1000;
/// Where the port's locals go: never mapped by the game (the kernel's
/// half), like ffx-rust's own frames (`ffx_battle::command::COST_FRAME`).
const FRAME_AT: u32 = 0xfe00_0000;
const PAGE: usize = 0x1000;

/// Game memory to read: `false` when any byte of the range is not mapped.
pub trait Source {
    fn read(&self, addr: u32, out: &mut [u8]) -> bool;
}

impl Source for Arc<Arena> {
    fn read(&self, addr: u32, out: &mut [u8]) -> bool {
        if !self.is_mapped(addr, out.len()) {
            return false;
        }
        self.read_bytes(addr, out);
        true
    }
}

/// The game's memory with writes kept aside: pages are copied on their
/// first write, unmapped bytes read as 0.
pub struct Overlay<'a, S: Source> {
    source: &'a S,
    pages: HashMap<u32, Box<[u8; PAGE]>>,
}

impl<'a, S: Source> Overlay<'a, S> {
    pub fn new(source: &'a S) -> Self {
        Self {
            source,
            pages: HashMap::new(),
        }
    }

    fn page(&mut self, n: u32) -> &mut [u8; PAGE] {
        let source = self.source;
        self.pages.entry(n).or_insert_with(|| {
            let mut p = Box::new([0u8; PAGE]);
            let at = n << 12;
            if !source.read(at, &mut p[..]) {
                // partly mapped: byte by byte
                for (i, b) in p.iter_mut().enumerate() {
                    let mut one = [0u8];
                    #[allow(clippy::cast_possible_truncation)] // below 0x1000
                    if source.read(at.wrapping_add(i as u32), &mut one) {
                        *b = one[0];
                    }
                }
            }
            p
        })
    }
}

impl<S: Source> Mem for Overlay<'_, S> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        if self.pages.is_empty() {
            if !self.source.read(addr, out) {
                out.fill(0);
            }
            return;
        }
        let mut done = 0;
        while done < out.len() {
            #[allow(clippy::cast_possible_truncation)] // a read is a few bytes
            let at = addr.wrapping_add(done as u32);
            let offset = (at as usize) & (PAGE - 1);
            let n = (PAGE - offset).min(out.len() - done);
            let chunk = &mut out[done..done + n];
            match self.pages.get(&(at >> 12)) {
                Some(p) => chunk.copy_from_slice(&p[offset..offset + n]),
                None => {
                    if !self.source.read(at, chunk) {
                        chunk.fill(0);
                    }
                }
            }
            done += n;
        }
    }

    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        let mut done = 0;
        while done < data.len() {
            #[allow(clippy::cast_possible_truncation)] // a write is a few bytes
            let at = addr.wrapping_add(done as u32);
            let offset = (at as usize) & (PAGE - 1);
            let n = (PAGE - offset).min(data.len() - done);
            self.page(at >> 12)[offset..offset + n].copy_from_slice(&data[done..done + n]);
            done += n;
        }
    }

    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

/// One turn of the order: the actor and its CTB then (the time to it).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Turn {
    pub actor: u8,
    pub ticks: u16,
}

impl Turn {
    const NONE: Self = Self {
        actor: 0xff,
        ticks: 0,
    };
}

/// A battle actor taking part (`+0xdc8`).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Battler {
    pub index: u8,
    /// Bit 0 in the turn order, 1 KO'd, 2 hasted, 3 slowed, 4 shown,
    /// 5 petrified, 6 enemy overdrive bar shown (lane B272: `MsGetChrLimitBarFlag`
    /// gates `+0x718`, `+0x719`, `+0x15`, `+0x40 != 0.0`, `!dead`, `limit_max > 0`),
    /// 7 not a target ([`not_a_target`], lane B292; clear from an older library).
    pub flags: u8,
    /// The CTB icon's kind and number (`+0x5c2`, `+0x5c3`,
    /// `TODrawBtlCtbParts`): kinds 0x14 and 0x16 are numbered per kind in
    /// the order the monsters appear, which is how the game tells two of a
    /// kind apart.
    pub icon_type: u8,
    pub icon_number: u8,
    /// Its ID (`+0xe`: `0x1000 +` the monster's number).
    pub id: u16,
    /// Its field character's slot (the snapshot's `Actor.slot`), -1 none.
    pub slot: i16,
    /// Its CTB (`+0x65c`) and what one rank of an action costs it
    /// (`MsGetNextCTB(actor, 1, 0, 0)`).
    pub ctb: u8,
    pub tick: u8,
    /// Lane B320: extra per-battler flags (wire byte 11, previously padding 0):
    /// bit 0 (`0x01`) overkill flag (`+0xf5f != 0`), bit 1 (`0x02`) overkill
    /// threshold spent (`+0x5a4 > 0 && +0xf60 <= 0 && NO_OVERKILL == 0`),
    /// bit 2 (`0x04`, lane B328) hidden from Sensor (`MsMenuCheckChrLook == 0`).
    pub extra_flags: u8,
    /// Its name in the game's encoding (`MsGetRamChrName`, `+0x540`).
    pub name: Vec<u8>,
    /// Its Overdrive gauge and the gauge's full mark (`+0x5bc`, `+0x5bd`).
    pub limit: u8,
    pub limit_max: u8,
    /// `MsCheckLeftWindow(actor)` for a party member: bit 0 a Trigger
    /// Command on offer (a free row of its specials page), bit 1 an
    /// Overdrive it can pay. Left on the main page opens that page. Bit 2
    /// (lane B28): its right page (Weapon, Armor, Escape…) lists a command,
    /// so Right on the main page opens it (`TOBtlGetMainPad`'s count of
    /// `MsGetSaveWindow(actor, 0xd)`, trailing 0xff entries not counted).
    pub left: u8,
    /// Where the game puts its head (lane B28): its model's optional
    /// position 1 (`Ch_OptposGet(chr, 1)`, what `MsGetChrHeadPos` reads),
    /// and the height of its feet (`y` of the bottom position `+0x694`),
    /// field space as the game computed them this update. `None` without a
    /// model or when the model has no point 1.
    pub head: Option<Head>,
    /// Lane B272: active lasting statuses packed from the battle actor's own
    /// fields (`docs/formats/battle.md`, `TOBtlMakeStatusBuff`):
    /// - bits 0..12: `+0x606` (KO/Zombie/Petrify/Poison/Breaks/Confuse/Berserk/Provoke/Threaten)
    /// - bits 12..25: `+0x608..=+0x614` nonzero duration counters (Sleep..Slow)
    /// - bits 25..40: `+0x616` extra status bits (Scan..Doom)
    pub status_mask: u64,
    /// Lane B328: monster overkill threshold (`+0x5a4`), 0 under `NO_OVERKILL`,
    /// when non-positive, or for party actors.
    pub overkill_threshold: i32,
    /// Lane B328: live overkill damage still needed by the current action
    /// (`+0xf60`, clamped to `>= 0`), 0 once spent, under `NO_OVERKILL`,
    /// when threshold is not positive, or for party actors.
    pub overkill_left: i32,
    /// Lane B375: Doom countdown (`+0x5c8`, `STAT_DEATH_SENTENCE_COUNT`) and its
    /// initial value (`+0x5c9`, `STAT_DEATH_SENTENCE_START`). Active while
    /// `status_mask` bit 39 (`+0x616 & 0x4000`) is set.
    pub doom_counter: u8,
    pub doom_counter_init: u8,
    /// Lane B375: the 13 status duration counters (`+0x608..=+0x614`: Sleep,
    /// Silence, Darkness, Shell, Protect, Reflect, NulTide, NulBlaze, NulShock,
    /// NulFrost, Regen, Haste, Slow). 0 = off, 1..=253 = finite count, 254/255 = forever.
    pub status_counters: [u8; 13],
}

/// A battler's head and feet as its model's points give them (field space,
/// `y` down: the feet are below the head when `feet > head[1]`). Kept as the
/// `f32`s' bits, as the game stored them (finite: [`head`] checks).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Head {
    pub head: [u32; 3],
    pub feet: u32,
}

impl Head {
    #[must_use]
    pub fn at(f: [f32; 3], feet: f32) -> Self {
        Self {
            head: f.map(f32::to_bits),
            feet: feet.to_bits(),
        }
    }
}

/// The model's optional positions (`Ch_OptposCalc`, 16 bytes each: x, y, z,
/// and w 1 when the point exists) and its bottom position.
const CHR_OPTPOS: u32 = 0x524;
const CHR_OPTPOS_BOTTOM: u32 = 0x694;

/// [`Battler::head`] of field character `chara` (0: none). Only the point
/// itself counts: `Ch_OptposGet` would fall back on position 0 or the root,
/// which is the feet of most models.
fn head(mem: &impl Mem, chara: u32) -> Option<Head> {
    if chara == 0 {
        return None;
    }
    let p: [f32; 4] = mem.read(chara.wrapping_add(CHR_OPTPOS + 16));
    let feet: f32 = mem.read(chara.wrapping_add(CHR_OPTPOS_BOTTOM + 4));
    let finite = p.iter().all(|v| v.is_finite()) && feet.is_finite();
    (finite && p[3] != 0.0).then(|| Head::at([p[0], p[1], p[2]], feet))
}

/// A command with its user and targets (a cue entry, 0x48 bytes).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Action {
    pub actor: u8,
    pub command: u16,
    pub targets: u32,
}

impl Action {
    const NONE: Self = Self {
        actor: 0xff,
        command: 0xffff,
        targets: 0,
    };
}

/// A character's progress to its next sphere level.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Growth {
    /// `MsGetNextAP`: the AP its current level takes.
    pub next_ap: i32,
    /// The AP it has toward it (`MsGetSaveNextAP`).
    pub ap: u32,
    pub levels: u8,
    pub levels_spent: u8,
}

/// A row of the results screen's exchange list: a slot of the gear held
/// (`MsGetSaveWeapon`'s 22-byte record).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Gear {
    /// The ID the game lists (`0x5000 +` the slot).
    pub id: u16,
    /// `+0`: its name's record (`MsWeaponName`'s, with `character`).
    pub name: u16,
    /// `+2`: the slot holds gear (0: a free slot).
    pub in_use: u8,
    /// `+3`: bit 2 hidden, bits `0xd` lit by the exchange page.
    pub flags: u8,
    /// `+4`: whose it is.
    pub character: u8,
    /// `+6`: who wears it, `0xff` nobody.
    pub worn_by: u8,
}

/// A cell of the open command list.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Cell {
    /// The entry (`0xff` an empty cell, which the game draws blank).
    pub id: u16,
    /// `TOCheckBtlCommandUse(actor, id)`: below 0 the game greys it, -4
    /// it draws nothing (clamped to `i8`).
    pub usable: i8,
    /// The number the game draws at the cell's right (the list's
    /// [`List::value`] part), when it draws one.
    pub value: Option<u32>,
    /// It costs Overdrive gauge (`MsGetComData` `+0x26`, `limit_cost`).
    pub overdrive: bool,
    /// A piece of gear (the Weapon and Armor lists' `0x5000 + slot`, lane
    /// B28): its `g_Equipment` record as `MsGetSaveWeaponName` names it,
    /// the `w_name` record `| character << 16 | kana << 24`; 0 for any
    /// other cell.
    pub gear: u32,
}

/// A piece of gear's equipment record (`g_Equipment`, 22 bytes; ffx-rust's
/// kernel schema, `EQUIPMENT_FIELDS`) as the comparison pane needs it (lane
/// B80).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Piece {
    /// The ID (`0x5000 +` the slot).
    pub id: u16,
    /// Its name record as a [`Cell::gear`] carries it (`w_name` record |
    /// character << 16 | kana << 24 | 1 << 31).
    pub name: u32,
    /// `+5`: 0 weapon, 1 armour.
    pub armor: u8,
    /// `+8`, `+9`: the weapon's damage formula and power (the actor's
    /// `+0x5c1`, `+0x5c7`).
    pub formula: u8,
    pub power: u8,
    /// `+0xa`: the crit bonus (weapon and armour add up into `+0x5d8`).
    pub crit: u8,
    /// `+0xb`: ability slots.
    pub slots: u8,
    /// `+0xe..+0x15`: the auto-abilities, `0x8000 +` an `a_ability` ID;
    /// `0xff` (or 0) an empty slot.
    pub abilities: [u16; 4],
}

/// Lane B80: while the battle's Weapon or Armor list is open, the piece
/// under its cursor and the one the choosing character wears of that kind.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Compare {
    /// 0 weapon, 1 armour (the kind of the piece under the cursor).
    pub armor: u8,
    /// The piece under the cursor (`None`: the cursor is on an empty cell).
    pub selected: Option<Piece>,
    /// The piece worn (`ply_save` `+0x2d` weapon, `+0x2e` armour; `None`
    /// when nothing of that kind is worn).
    pub worn: Option<Piece>,
}

impl Compare {
    /// The cursor is on the piece worn.
    #[must_use]
    pub fn on_worn(&self) -> bool {
        matches!((self.selected, self.worn), (Some(s), Some(w)) if s.id == w.id)
    }
}

/// The open command list as the game lays it out (`g_BtlActionDepth`'s
/// record).
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct List {
    pub depth: i8,
    /// The record's kind byte (`+2`, 1 the target pick) and its window
    /// kind (`+6`).
    pub kind: u8,
    pub window: u8,
    /// The page the list is under (lane B28): level 1's window kind (0xc
    /// the left page, 0xd the right one, another a main page command's
    /// list), 0 at the main page itself.
    pub page: u8,
    pub actor: u8,
    /// Down moves the cursor this many entries and Right one.
    pub columns: u8,
    pub rows: u8,
    pub first: i16,
    pub cursor: i16,
    /// The part whose number the cells carry: 2 item counts, 4 MP costs, 5
    /// HP, 6 MP (`cmdwin`'s `Part`), 0 none.
    pub value: u8,
    pub cells: Vec<Cell>,
    /// Lane B80: the gear comparison while the list is a Weapon or Armor
    /// list with its cursor on a cell (`None` otherwise).
    pub compare: Option<Compare>,
}

/// A reserve party member eligible to be swapped in (`MsGetSaveWindow(actor, 0xa)`:
/// character `0..8` with `+0x10 != 0 && +0xdc8 == 0 && +0xdcd == 0`; lane B85).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ReserveMember {
    pub index: u8,
    /// Bit 0 KO (`+0xdcc`), 1 petrified (`+0x606 & 4`), 2 hasted (`+0x613`), 3 slowed (`+0x614`).
    pub flags: u8,
    pub limit: u8,
    pub limit_max: u8,
    /// Field character slot in `g_ChrArray` (`-1` none), for live portraits.
    pub slot: i16,
    pub hp: i32,
    pub max_hp: i32,
    pub mp: i32,
    pub max_mp: i32,
    /// Active status labels in raw FFX text encoding (`MsMenuGetText(1, id, 1)`).
    pub statuses: Vec<Vec<u8>>,
    /// Lane B284: the equipped weapon and armour model ids (`0x4000 | n`, 0 none), read as the party picker reads
    /// them (`party_picker::equipped_gear_models`). The game loads no gear actors for a member who starts a battle in
    /// reserve, so the switch portraits load these models themselves. Not in the "FXBV" bytes
    /// (`ffxu_battle_reserve_gear`).
    pub weapon_model: u16,
    pub armour_model: u16,
}

/// Lane B374: the battle gil window (window kinds 0x15/0x16: Spare Change,
/// Bribe, Yojimbo's Pay), `TOInitGilInput`'s block at `0x01340454` that
/// `TOWaitBtlWinInputGil` drives (`ffx_system::tolib::bridge::gil`).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct GilInput {
    /// The window kind (0x15 or 0x16) and the command whose list it is
    /// (the open level's first cell: 0x3121 Spare Change/Bribe, 0x3122 Pay).
    pub window: u8,
    pub command: u16,
    /// The number of places (the highest digit + 1) and the cursor's place
    /// (0 the ones).
    pub places: u8,
    pub digit: u8,
    /// The party's gil, the most the window takes, the amount entered and
    /// the gil that would be left.
    pub owned: i32,
    pub most: i32,
    pub amount: i32,
    pub left: i32,
}

/// The battle gil window kinds (`TOBtlSetWindowLayout`'s 0x15/0x16).
pub const GIL_WINDOWS: [u8; 2] = [0x15, 0x16];

/// Lane B374: the gil window's state while the open list is one, else `None`.
fn gil_input(mem: &impl Mem, list: &List) -> Option<GilInput> {
    use ffx_system::tolib::bridge::gil;
    if list.kind == 1 || !GIL_WINDOWS.contains(&list.window) {
        return None;
    }
    let top = mem.read::<i16>(gil::TOP_DIGIT);
    let digit = mem.read::<i16>(gil::DIGIT);
    // the game keeps the cursor within 0..=8 (`wait_btl_win_input_gil`): anything else is not its block yet
    if !(0..=8).contains(&top) || !(0..=top).contains(&digit) {
        return None;
    }
    let byte = |v: i16| u8::try_from(v).unwrap_or(0);
    Some(GilInput {
        window: list.window,
        command: list.cells.first().map_or(0, |c| c.id),
        places: byte(top) + 1,
        digit: byte(digit),
        owned: mem.read(gil::OWNED),
        most: mem.read(gil::MOST),
        amount: mem.read(gil::AMOUNT),
        left: mem.read(gil::LEFT),
    })
}

/// What the battle UI shows of one update.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct View {
    pub update: u32,
    pub in_battle: bool,
    /// The game's own CTB window is hidden.
    pub ctb_hidden: bool,
    /// The actors the game's CTB window marks (the open command's targets).
    pub window_targets: u32,
    pub battlers: Vec<Battler>,
    /// The order as it stands.
    pub turns: [Turn; TURNS],
    /// The order with the menu command applied (`turns` without one).
    pub preview_turns: [Turn; TURNS],
    /// The rows of the game's own CTB window as it last arranged them.
    pub window: [Turn; WINDOW_ROWS],
    /// The menu command the preview is for and its CTB rank.
    pub preview: Option<(Action, u8)>,
    /// The command running now.
    pub acting: Action,
    /// Monsters overkilled this battle and their AP bonus (overkill AP less
    /// plain AP, before the characters' own multipliers).
    pub overkills: u16,
    pub overkill_ap: u32,
    pub growth: Vec<Growth>,
    /// The gear the results screen's exchange lists, in the game's order
    /// (empty unless the spoils don't fit), and whether names are in kana.
    pub gear: Vec<Gear>,
    pub kana: bool,
    /// The open command list, `None` without one.
    pub list: Option<List>,
    /// Lane B92: true while `STATUS == 1` (active combat), false while ending
    /// (`STATUS >= 2`) or outside battle.
    pub battle_active: bool,
    /// Lane B92: the game's live target lists (`TOBtlMakeTargetTargetBit`)
    /// while active combat has a target pick open (`kind == 1`), else `None`.
    pub targets: Option<TargetLists>,
    /// Under water now ([`WATER_BATTLE`], [`WATER_FIELD`], [`WATER_EVENT`],
    /// [`WATER_MAP`]; lane R8), read in and out of battles.
    pub water: u8,
    /// Lane B49: the target window's key layout, `g_BtlPadOrientation`
    /// (`0x0112c9cd`, `MsBattleCursorType`, 0..=3; the battle script sets it
    /// with native `0x7099` as it moves the camera). `TOBtlGetTargetPad`
    /// takes its keys from it: 0 Up/Down walk the side (Up back), 1 the same
    /// with Down back, 2 Left/Right walk it (Right back), 3 Left back; the
    /// other pair swaps the side.
    pub cursor_type: u8,
    /// Lane B85: party swap availability ([`SWAP_ALLOWED`]..=[`SWAP_UNAVAILABLE`])
    /// for the choosing actor.
    pub swap_status: u8,
    /// Lane B85: reserve party members in the Change window's order, with live
    /// HP, MP, Overdrive gauge, and active status strings.
    pub reserve: Vec<ReserveMember>,
    /// Lane B107: pending gear spoil model ids (`0x4000 | n`, up to 8) from
    /// `g_BtlCountsBattle` (`0x02310ea0`, populated as monsters die during the
    /// battle so 3D models can pre-import before the results screen opens).
    pub spoil_models: Vec<u16>,
    /// Lane B189: the aeons of the open summon list (`None` unless the open
    /// list is one), for `ffxu_battle_aeons` (kept out of the "FXBV" bytes).
    pub aeons: Option<crate::aeon_preview::Preview>,
    /// Lane B320: `MsGetBattleScene` (`field << 16 | formation`, 0 outside
    /// battle), for `ffxu_battle_scene` (kept out of the "FXBV" bytes).
    pub scene: u32,
    /// Lane B374: the gil window's digits while the open list is one
    /// (Bribe, Spare Change, Yojimbo's Pay), for `ffxu_battle_gil_input`
    /// (kept out of the "FXBV" bytes).
    pub gil: Option<GilInput>,
    /// Lane B430: the steals of the battle so far, each recorded where the
    /// game's own command calculation flagged it ([`register_steals`]), for
    /// `ffxu_battle_stolen` (kept out of the "FXBV" bytes). They stay through
    /// the results screen, which the game shows once its battle state is
    /// gone, till the next battle.
    pub stolen: StolenList,
}

/// Lane B430: one steal of the battle (Steal's item, Mug's item or gil), read
/// from the game's own hit record as its calculation flags it: who stole
/// (`actor`), the item and its count (gil 0), or the gil taken (item 0,
/// count 0).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Stolen {
    pub actor: u8,
    pub item: u16,
    pub count: u8,
    pub gil: u32,
}

impl Stolen {
    const NONE: Self = Self { actor: 0, item: 0, count: 0, gil: 0 };
}

/// Lane B430: the most steals that are kept of one battle (the rest are
/// dropped), so the most [`stolen_into`] hands out.
pub const MAX_STOLEN: usize = 32;

/// Lane B430: the bytes of one steal record [`stolen_into`] writes.
pub const STOLEN_RECORD: usize = 8;

/// Lane B430: a battle that begins once the game read out of a battle state
/// this many updates in a row while steals were kept (the results screen, then
/// the field) is a new one and starts without them; a shorter gap keeps them.
pub const NEW_BATTLE_AFTER: u32 = 8;

/// Lane B430: a battle's steals in the order they came, at most [`MAX_STOLEN`].
/// Fixed in size: a view copies it each update without allocating.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct StolenList {
    items: [Stolen; MAX_STOLEN],
    len: u8,
}

impl StolenList {
    const EMPTY: Self = Self { items: [Stolen::NONE; MAX_STOLEN], len: 0 };

    /// The steals in the order they came.
    #[must_use]
    pub fn as_slice(&self) -> &[Stolen] {
        &self.items[..usize::from(self.len)]
    }

    /// Lane B430: no steal was kept.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.len == 0
    }

    /// Lane B430: one more steal unless the list is full.
    fn push(&mut self, stolen: Stolen) {
        if usize::from(self.len) < MAX_STOLEN {
            self.items[usize::from(self.len)] = stolen;
            self.len += 1;
        }
    }
}

impl Default for StolenList {
    fn default() -> Self {
        Self::EMPTY
    }
}

/// The game's live target lists (`TOBtlMakeTargetTargetBit`, lane B92).
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct TargetLists {
    /// `0x0133_d0e0` (0 single/ordered, 1 group, 2 whole side, 3 self).
    pub mode: u8,
    /// `0x0133_d180[0..P]`, each entry a battler bitmask in cursor order.
    pub party: Vec<u32>,
    /// `0x0133_d1d4[0..M]`, each entry a battler bitmask in cursor order.
    pub monsters: Vec<u32>,
}

impl Default for View {
    fn default() -> Self {
        Self {
            update: 0,
            in_battle: false,
            ctb_hidden: false,
            window_targets: 0,
            battlers: Vec::new(),
            turns: [Turn::NONE; TURNS],
            preview_turns: [Turn::NONE; TURNS],
            window: [Turn::NONE; WINDOW_ROWS],
            preview: None,
            acting: Action::NONE,
            overkills: 0,
            overkill_ap: 0,
            growth: Vec::new(),
            gear: Vec::new(),
            kana: false,
            list: None,
            battle_active: false,
            targets: None,
            water: 0,
            cursor_type: 0,
            swap_status: SWAP_UNAVAILABLE,
            reserve: Vec::new(),
            spoil_models: Vec::new(),
            aeons: None,
            scene: 0,
            gil: None,
            stolen: StolenList::default(),
        }
    }
}

/// Lane B430: an actor's hit records (`MsGetActionBuffer`: `+0x774` and
/// `+0xa4c`, 0x2d8 bytes each).
const HIT_RECORDS: [u32; 2] = [0x774, 0xa4c];

/// The overkills seen so far in the running battle, the steals (lane B430),
/// plus the per-battle `STATUS_ROM` cache for the Summon list preview. All of
/// it starts over when the game is out of its battle state, except the steals,
/// which wait for the results screen and end with the next battle.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Overkills {
    seen: u32,
    pub count: u16,
    pub ap: u32,
    /// Lane B430: the battle's steals in order, at most [`MAX_STOLEN`].
    stolen: StolenList,
    /// Lane B430: updates in a row read out of a battle state while steals
    /// were kept.
    out_of_battle: u32,
    aeon_cache: crate::aeon_preview::Cache,
}

impl Overkills {
    /// Lane B430: the game is out of its battle state, as it is while it shows
    /// the results of the battle just fought: all but the steals starts over.
    fn leave_battle(&mut self) {
        *self = Self {
            stolen: self.stolen,
            out_of_battle: self.out_of_battle.saturating_add(1),
            ..Self::default()
        };
    }
}

/// `MsCalcCommand(cue, k)` (`0x0078_92e0`): a command's calculation, where
/// Steal and Mug write what they took into a hit record of each target
/// (`ffx-battle` `stat.rs`).
const MS_CALC_COMMAND: u32 = 0x0078_92e0;

/// Lane B430: true while the hook below is in the game's calculation (a
/// nested one's steals are the outer calculation's to take).
static IN_CALC: AtomicBool = AtomicBool::new(false);

/// Lane B430: the steals the hook took, for the observer's next [`read`].
#[cfg(not(test))]
static PENDING: Mutex<StolenList> = Mutex::new(StolenList::EMPTY);

// Lane B430: the same, per thread: the tests run in parallel, each with its own.
#[cfg(test)]
thread_local! {
    static PENDING: std::cell::RefCell<StolenList> = const { std::cell::RefCell::new(StolenList::EMPTY) };
}

fn with_pending<R>(f: impl FnOnce(&mut StolenList) -> R) -> R {
    #[cfg(not(test))]
    {
        let mut pending = PENDING.lock().unwrap_or_else(PoisonError::into_inner);
        f(&mut pending)
    }
    #[cfg(test)]
    {
        PENDING.with(|p| f(&mut p.borrow_mut()))
    }
}

/// Chains the steal recorder on `MsCalcCommand` (before the boot).
///
/// A steal's flags live in the hit record only from its calculation to the hit
/// frame that shows the message and clears them (`AfterDamageProcess`), which
/// is often within one update: reading them at the update boundary missed most
/// steals live. So the recorder reads them where they are set: around each
/// command's calculation, and takes the records whose flags were not set
/// before it ran.
pub fn register_steals(table: &mut Table) {
    assert!(
        table.chain(MS_CALC_COMMAND, Link::Rust(on_calc_command)),
        "missing MsCalcCommand port {MS_CALC_COMMAND:#x}"
    );
}

fn on_calc_command(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() || IN_CALC.swap(true, Ordering::AcqRel) {
        return next.call(e, args);
    }
    let before = steal_flags(&e.mem());
    let ret = next.call(e, args);
    IN_CALC.store(false, Ordering::Release);
    let fresh = {
        let mem = e.mem();
        let after = steal_flags(&mem);
        [after[0] & !before[0], after[1] & !before[1]]
    };
    if fresh != [0; 2] {
        let mem = e.mem();
        with_pending(|pending| take_flagged(&mem, fresh, pending));
    }
    ret
}

/// Lane B430: the steal flags of every hit record: `[0]` the item steals
/// (`+7`), `[1]` the gil steals (`+0xc`); bit `2 * actor + record`.
#[must_use]
fn steal_flags<M: Mem>(mem: &M) -> [u64; 2] {
    let mut flags = [0; 2];
    for actor in 0..ACTORS {
        let a = ms_get_chr(mem, actor);
        for (at, i) in HIT_RECORDS.iter().zip(0u32..) {
            let rec = a.wrapping_add(*at);
            let bit = 1u64 << (2 * actor + i);
            if mem.read::<u8>(rec.wrapping_add(7)) != 0 {
                flags[0] |= bit;
            }
            if mem.read::<u8>(rec.wrapping_add(0xc)) != 0 {
                flags[1] |= bit;
            }
        }
    }
    flags
}

/// Lane B430: the steals of the hit records whose flags were set since the
/// calculation began (`fresh`: bits of [`steal_flags`]), in the order of the
/// actors they were taken from.
/// An item steal is the record's item `+0xa` with its count `+8` (0xffff:
/// something to steal but missed, 0: nothing to steal); a gil steal is the
/// gil `+0x10` (u32::MAX: none to take, 0: missed). `+2` says who stole. A
/// record that took both (Steal with Mug) is two steals, the item first.
fn take_flagged<M: Mem>(mem: &M, fresh: [u64; 2], stolen: &mut StolenList) {
    for (kind, mut bits) in fresh.into_iter().enumerate() {
        while bits != 0 {
            let bit = bits.trailing_zeros();
            bits &= bits - 1;
            let rec = ms_get_chr(mem, bit / 2).wrapping_add(HIT_RECORDS[usize::try_from(bit % 2).unwrap_or(0)]);
            let actor = mem.read::<u8>(rec.wrapping_add(2));
            let taken = if kind == 0 {
                let count = mem.read::<u16>(rec.wrapping_add(8));
                let item = mem.read::<u16>(rec.wrapping_add(0xa));
                (count != 0 && count != 0xffff && item != 0).then_some(Stolen {
                    actor,
                    item,
                    count: u8::try_from(count.min(99)).unwrap_or(99),
                    gil: 0,
                })
            } else {
                let gil = mem.read::<u32>(rec.wrapping_add(0x10));
                (gil != 0 && gil != u32::MAX).then_some(Stolen { actor, item: 0, count: 0, gil })
            };
            if let Some(s) = taken {
                eprintln!(
                    "ffxu battle: character {} stole {}",
                    s.actor,
                    if s.item != 0 { format!("item {:#x} x{}", s.item, s.count) } else { format!("{} gil", s.gil) }
                );
                stolen.push(s);
            }
        }
    }
}

/// Lane B430: the steals the hook took since the last read join `overkills`.
fn take_pending(overkills: &mut Overkills) {
    with_pending(|pending| {
        for s in pending.as_slice() {
            overkills.stolen.push(*s);
        }
        *pending = StolenList::EMPTY;
    });
}

fn list(mem: &mut impl Mem) -> [Turn; TURNS] {
    let at = ms_get_ctb_list(mem, 0, FRAME_AT);
    debug_assert_eq!(CTB_FRAME, 0xc8);
    let mut turns = [Turn::NONE; TURNS];
    for (k, t) in (0u32..).zip(turns.iter_mut()) {
        *t = Turn {
            actor: mem.read(at + 4 * k),
            ticks: mem.read(at + 4 * k + 2),
        };
    }
    turns
}

fn window(mem: &impl Mem) -> [Turn; WINDOW_ROWS] {
    let mut rows = [Turn::NONE; WINDOW_ROWS];
    for (k, t) in (0u32..).zip(rows.iter_mut()) {
        let row: u32 = mem.read(CTB_WINDOW_SLOTS + 4 * k);
        if row == 0 || mem.read::<u8>(row) == 0 {
            continue;
        }
        let ticks = mem.read::<i32>(row.wrapping_add(8)).clamp(0, 0xffff);
        *t = Turn {
            actor: mem.read(row.wrapping_add(1)),
            ticks: u16::try_from(ticks).unwrap_or(u16::MAX),
        };
    }
    rows
}

fn action(mem: &impl Mem, entry: u32) -> Action {
    let first: u16 = mem.read(entry + 8);
    let second: u16 = mem.read(entry + 0xa);
    Action {
        actor: mem.read(entry),
        // as `TOControlMsSetMenuCommand` hands it to the CTB window
        command: if second == 0xff { first } else { second },
        targets: mem.read(entry + 0x10),
    }
}

/// Packs actor `i`'s active lasting statuses into a 40-bit mask from the
/// battle actor's own fields (`docs/formats/battle.md`, `TOBtlMakeStatusBuff`):
/// - bits `0..=10`: `+0x606` bits 0..=10 (KO, Zombie, Petrify, Poison, Breaks,
///   Confuse, Berserk, Provoke), with KO/Petrify OR'd from `+0xdcc`/`+0xdce`
/// - bit `11`: Threaten (`MsGetStatusThreat`: `+0x606 & 0x800 != 0 && +0x5c6 == 0xff`)
/// - bits `12..=24`: `+0x608..=+0x614` nonzero duration counters (Sleep, Silence,
///   Darkness, Shell, Protect, Reflect, NulTide, NulBlaze, NulShock, NulFrost,
///   Regen, Haste, Slow)
/// - bits `25..=39`: `+0x616` bits 0..=14 (Scan, Distills, Shield, Boost, Eject,
///   Auto-Life, Curse, Defend, Guard, Sentinel, Doom)
fn read_status_mask(mem: &impl Mem, i: u32, a: u32, dead: bool, stone: bool) -> u64 {
    let perm: u16 = mem.read(a.wrapping_add(0x606));
    let mut mask = u64::from(perm & 0x07ff);
    if dead {
        mask |= 1u64 << 0;
    }
    if stone {
        mask |= 1u64 << 2;
    }
    if ffx_battle::minor::bridge::ms_get_status_threat(mem, i) == 1 {
        mask |= 1u64 << 11;
    }
    for k in 0..13u32 {
        if mem.read::<u8>(a.wrapping_add(0x608 + k)) != 0 {
            mask |= 1u64 << (12 + k);
        }
    }
    let extra: u16 = mem.read(a.wrapping_add(0x616));
    mask |= u64::from(extra & 0x7fff) << 25;
    mask
}

/// Lane B292 / B334: an actor that is not a real combat target, so FFXU shows
/// no HP label, boss bar, fiend plate, gauge or Lua enemy row for it:
/// - Its cursor flag `+0xdd9` (`STAT_CURSOR`, property `0x52`) is 0:
///   `MsGetCursorTarget` and `MsCheckTargetsGone` skip it (Cid and the Magic
///   Urn on the airship, Fire Rifles, the Oasis "???").
/// - A monster slot (`>= 20`) whose ID (`+0xe`) is `0xffff`: the formation
///   leaves it empty, and `MsSetRamChrData` skips it, so its `+0xdc8` is stale
///   from an earlier battle.
/// - Lane B334: a monster slot (`>= 20`) whose event-object flag `+0xddd`
///   (`STAT_EVENT_CHR`, property `0x50`) is nonzero: interactive battlefield
///   props excluded from all normal combat commands (`+0x1a` bit `0x800 == 0`:
///   Attack, Scan, Skills, Specials, Items, White Magic, Overdrives) and
///   targeted only by Trigger Commands or tier-1 elementals — across all 361
///   monsters, Spectral Keeper's glyph circles (`m146`, `+0xdde = 0x3103` Move
///   only), Oblitzerator's Crane (`m133`), and Evrae Altana's Gate Locks
///   (`m162`/`m171`). Normal multi-part bosses (Sinscales `m115`, Gui
///   Head/Arms, Mortibody, Mortiorchis, Negator, Genais, Yu Pagodas, Penance
///   Arms) keep `+0xddd == 0` and stay targets.
fn not_a_target(index: u32, cursor: u8, id: u16, event_chr: u8) -> bool {
    cursor == 0 || (index >= FIRST_MONSTER && (id == 0xffff || event_chr != 0))
}

fn battlers(mem: &mut impl Mem) -> Vec<Battler> {
    let chars: u32 = mem.read(CHR_ARRAY);
    let count = mem.read::<i32>(CHR_COUNT).clamp(0, 256).cast_unsigned();
    let no_overkill = ffx_battle::death::bridge::NO_OVERKILL.get(mem) != 0;
    (0..ACTORS)
        .filter_map(|i| {
            let a = ms_get_chr(mem, i);
            let b = |o: u32| mem.read::<u8>(a.wrapping_add(o));
            if b(0xdc8) == 0 {
                return None;
            }
            let dead = b(0xdcc) != 0;
            let stone = b(0x606) & 4 != 0;
            let (limit, limit_max) = (b(0x5bc), b(0x5bd));
            let limit_bar = !dead
                && limit_max > 0
                && b(0x718) != 0
                && b(0x719) != 0
                && b(0x15) != 0
                && f32::from_bits(mem.read::<u32>(a.wrapping_add(0x40))) != 0.0;
            let mut flags = u8::from(b(0xdd7) != 0 && !dead && !stone);
            flags |= u8::from(dead) << 1;
            flags |= u8::from(b(0x613) != 0) << 2;
            flags |= u8::from(b(0x614) != 0) << 3;
            flags |= u8::from(b(0xdd2) != 0) << 4;
            flags |= u8::from(stone) << 5;
            flags |= u8::from(limit_bar) << 6;
            let id: u16 = mem.read(a.wrapping_add(0xe));
            flags |= u8::from(not_a_target(i, b(0xdd9), id, b(0xddd))) << 7;
            let status_mask = read_status_mask(mem, i, a, dead, stone);
            let chara: u32 = mem.read(a);
            let slot = if chars != 0 && chara >= chars && (chara - chars).is_multiple_of(CHR_SIZE) {
                let n = (chara - chars) / CHR_SIZE;
                if n < count {
                    i16::try_from(n).unwrap_or(-1)
                } else {
                    -1
                }
            } else {
                -1
            };
            let name: Vec<u8> = (0..NAME_BYTES as u32)
                .map(|k| b(0x540 + k))
                .take_while(|&c| c != 0)
                .collect();
            let (icon_type, icon_number, ctb) = (b(0x5c2), b(0x5c3), b(0x65c));
            let tick = ffx_battle::damage::bridge::ms_get_next_ctb(mem, a, 1, 0, 0);
            let mut extra_flags = 0u8;
            let mut overkill_threshold = 0i32;
            let mut overkill_left = 0i32;
            if i >= FIRST_MONSTER {
                if mem.read::<u8>(a.wrapping_add(0xf5f)) != 0 {
                    extra_flags |= 1;
                }
                let threshold = mem.read::<i32>(a.wrapping_add(0x5a4));
                let counter = mem.read::<i32>(a.wrapping_add(0xf60));
                if !no_overkill && threshold > 0 {
                    overkill_threshold = threshold;
                    overkill_left = counter.max(0);
                    if counter <= 0 {
                        extra_flags |= 2;
                    }
                }
                if ffx_battle::flow::bridge::ms_menu_check_chr_look(mem, i) == 0 {
                    extra_flags |= 4;
                }
            }
            let doom_counter: u8 = mem.read(a.wrapping_add(0x5c8));
            let doom_counter_init: u8 = mem.read(a.wrapping_add(0x5c9));
            let mut status_counters = [0u8; 13];
            for (k, dst) in status_counters.iter_mut().enumerate() {
                #[allow(clippy::cast_possible_truncation)]
                let off = 0x608 + k as u32;
                *dst = mem.read(a.wrapping_add(off));
            }
            Some(Battler {
                index: i.to_le_bytes()[0],
                flags,
                icon_type,
                icon_number,
                id,
                slot,
                ctb,
                tick: u8::try_from(tick).unwrap_or(u8::MAX),
                extra_flags,
                name,
                limit,
                limit_max,
                left: 0,
                head: head(mem, chara),
                status_mask,
                overkill_threshold,
                overkill_left,
                doom_counter,
                doom_counter_init,
                status_counters,
            })
        })
        .collect()
}

fn growth(mem: &mut impl Mem) -> Vec<Growth> {
    (0..CHARACTERS)
        .map(|c| {
            let save = PLY_SAVE + c * PLY_SAVE_SIZE;
            Growth {
                next_ap: ffx_battle::menu::bridge::ms_get_next_ap(mem, c.cast_signed()),
                ap: mem.read(save + 0x18),
                levels: mem.read(save + 0x3b),
                levels_spent: mem.read(save + 0x3c),
            }
        })
        .collect()
}

/// A gear cell's name record (`0x5000 + slot`, the Weapon and Armor
/// lists' ids, `MsGetSaveWeaponList`): its slot's `w_name` record and
/// character, and the kana flag, as `MsGetSaveWeaponName` reads them; 0
/// for another id or a free slot.
fn gear_record(mem: &mut impl Mem, id: u16) -> u32 {
    if id >> 12 != 5 {
        return 0;
    }
    let slot = ffx_battle::save::bridge::ms_get_save_weapon(mem, u32::from(id), 0);
    if slot == 0 || mem.read::<u8>(slot.wrapping_add(2)) == 0 {
        return 0;
    }
    let name = u32::from(mem.read::<u16>(slot));
    let character = u32::from(mem.read::<u8>(slot.wrapping_add(4)));
    let kana = u32::from(mem.read::<u32>(SAVE_MENU) & 8 != 0);
    name | character << 16 | kana << 24 | 1 << 31
}

/// Lane B80: the equipment record of gear ID `id` (`0x5000 + slot`, or a
/// worn slot byte from `ply_save`), read through `MsGetSaveWeapon`; `None`
/// for 0xff, another kind of ID or a free slot.
fn piece(mem: &mut impl Mem, id: u16) -> Option<Piece> {
    if id == 0xff || (id >> 12 != 5 && id >> 12 != 0) {
        return None;
    }
    let slot = ffx_battle::save::bridge::ms_get_save_weapon(mem, u32::from(id), 0);
    if slot == 0 || mem.read::<u8>(slot.wrapping_add(2)) == 0 {
        return None;
    }
    let r: [u8; 22] = mem.read(slot);
    let mut abilities = [0xffu16; 4];
    for (k, a) in abilities.iter_mut().enumerate() {
        *a = u16::from_le_bytes([r[0xe + 2 * k], r[0xf + 2 * k]]);
    }
    let id = 0x5000 | (id & 0xfff);
    Some(Piece {
        id,
        name: gear_record(mem, id),
        armor: r[5],
        formula: r[8],
        power: r[9],
        crit: r[0xa],
        slots: r[0xb],
        abilities,
    })
}

/// Lane B80: the comparison for a list whose cursor is on cell `cursor` of
/// `cells`, for party actor `actor`: only when that cell is a piece of gear
/// (the Weapon and Armor lists' `0x5000 + slot`); the piece worn is the
/// actor's `ply_save` `+0x2d` (weapon) or `+0x2e` (armour), as
/// `MsSetRamChrParam` reads them.
fn compare(mem: &mut impl Mem, actor: u32, cursor: i16, cells: &[Cell]) -> Option<Compare> {
    let cell = cells.get(usize::try_from(cursor).ok()?)?;
    if cell.id >> 12 != 5 || actor >= FIRST_MONSTER {
        return None;
    }
    let selected = piece(mem, cell.id);
    // the list's kind from the piece under the cursor; a free slot under it says nothing, so any other gear cell's
    let armor = selected.map(|p| p.armor).or_else(|| {
        cells.iter().filter(|c| c.id >> 12 == 5 && c.id != cell.id).find_map(|c| piece(mem, c.id).map(|p| p.armor))
    })?;
    let save = PLY_SAVE + actor * PLY_SAVE_SIZE;
    let worn = piece(mem, u16::from(mem.read::<u8>(save + 0x2d + u32::from(armor.min(1)))));
    Some(Compare { armor: armor.min(1), selected, worn })
}

/// Whether actor `actor`'s right page lists a command, as Right on the main
/// page asks (`TOBtlGetMainPad`): `MsGetSaveWindow(actor, 0xd, &n)` with its
/// trailing empty (0xff) entries not counted.
fn right_page(mem: &mut impl Mem, actor: u32) -> bool {
    let count = CHECK_FRAME + 0x20;
    mem.write(count, 0u32);
    let list = ffx_battle::menu::bridge::ms_get_save_window(mem, actor, 0xd, count);
    let n = mem.read::<u32>(count).min(8);
    (0..n).any(|k| mem.read::<u16>(list.wrapping_add(2 * k)) != 0xff)
}

/// The exchange list of the results screen while it is open and the spoils
/// don't fit.
fn gear(mem: &mut impl Mem) -> Vec<Gear> {
    if mem.read::<u32>(MENU_MAIN_MASK) & MENU_BATTLE_END == 0 || mem.read::<u32>(END_GEAR_FULL) == 0
    {
        return Vec::new();
    }
    let list: u32 = mem.read(END_GEAR_LIST);
    if list == 0 {
        return Vec::new();
    }
    let n = mem
        .read::<i32>(END_GEAR_COUNT)
        .clamp(0, GEAR_ROWS.cast_signed());
    (0..n.cast_unsigned())
        .map(|k| {
            let id: u16 = mem.read(list.wrapping_add(2 * k));
            let slot = ffx_battle::save::bridge::ms_get_save_weapon(mem, u32::from(id), 0);
            if slot == 0 {
                return Gear {
                    id,
                    worn_by: 0xff,
                    ..Gear::default()
                };
            }
            let b = |o: u32| mem.read::<u8>(slot.wrapping_add(o));
            Gear {
                id,
                name: mem.read(slot),
                in_use: b(2),
                flags: b(3),
                character: b(4),
                worn_by: b(6),
            }
        })
        .collect()
}

/// The game's functions the command checks call, run as ffx-rust's ports
/// on `mem` (the overlay, so nothing they write reaches the game).
fn dispatch<M: Mem>(mem: &mut M, at: u32, a: &[u32]) -> u32 {
    let arg = |k: usize| a.get(k).copied().unwrap_or(0);
    match at {
        0x0079_a4b0 => ffx_battle::stat::bridge::ms_get_com_data(mem, arg(0), arg(1)),
        0x0079_a5b0 => ffx_battle::turn::bridge::ms_get_command_use(mem, arg(0), arg(1)),
        0x0078_c690 => ffx_battle::command::bridge::ms_check_use_command(
            mem,
            arg(0),
            arg(1),
            arg(2).cast_signed(),
        )
        .cast_unsigned(),
        0x0089_b5a0 => ffx_system::tolib::bridge::to_get_save_window(
            mem,
            arg(0),
            arg(1),
            arg(2),
            CHECK_FRAME + 0x10,
            dispatch,
        ),
        0x0078_5410 => ffx_battle::menu::bridge::ms_get_save_window(mem, arg(0), arg(1), arg(2)),
        _ => 0,
    }
}

/// `TOCheckBtlCommandUse(actor, id)` (0 and up usable, -1 and -2
/// refused, -3 an empty list, -4 hidden).
fn command_use(mem: &mut impl Mem, actor: u32, id: u32) -> i32 {
    ffx_system::tolib::bridge::to_check_btl_command_use(mem, actor, id, CHECK_FRAME, dispatch)
        .cast_signed()
}

/// The number a cell shows for part `part` (`TOBtlDrawCommandWindow`).
fn cell_value(mem: &mut impl Mem, part: u8, actor: u32, id: u32) -> Option<u32> {
    match part {
        2 => Some(ffx_battle::save::bridge::ms_get_save_item_num(mem, id)),
        4 => {
            let record = ffx_battle::stat::bridge::ms_get_com_data(mem, id, 0);
            Some(ffx_battle::command::bridge::ms_get_command_mp(mem, actor, record).cast_unsigned())
        }
        5 => Some(ffx_battle::actor::bridge::ms_get_ram_chr_hp(mem, id)),
        6 => Some(ffx_battle::actor::bridge::ms_get_ram_chr_mp(mem, id)),
        _ => None,
    }
}

/// Whether actor `actor` can open the party swap window (`0xa`) right now,
/// using the game's own rules (`TOBtlGetMainPad` / `TOBtlGetSidePad`:
/// `MsGetSaveChrSummon(actor) == 0 && TOCheckBtlCommandUse(actor, 0x3002) >= 0`).
fn swap_status(mem: &mut impl Mem, actor: u32) -> u8 {
    if actor >= FIRST_MONSTER {
        return SWAP_UNAVAILABLE;
    }
    if ffx_battle::save::bridge::ms_get_save_chr_summon(mem, actor) != 0 {
        return SWAP_AEON_ACTIVE;
    }
    // Without loaded command tables (synthetic fixtures without kernel tables)
    // command_use cannot classify 0x3002 meaningfully.
    if ffx_battle::stat::bridge::ms_get_com_data(mem, 0x3002, 0) == 0 {
        return SWAP_UNAVAILABLE;
    }
    match command_use(mem, actor, 0x3002) {
        r if r >= 0 => SWAP_ALLOWED,
        -3 | -4 => SWAP_NO_RESERVE,
        -1 | -2 => SWAP_FORBIDDEN,
        _ => SWAP_UNAVAILABLE,
    }
}

/// Reserve party members in the game's Change window (`0xa`) order
/// (`MsGetSaveWindow(actor, 0xa)`: `PARTY_EXTRA` order first, then `0..8`,
/// matching `+0x10 != 0 && +0xdc8 == 0 && +0xdcd == 0`), with their live
/// battle HP, MP, Overdrive gauge, field character slot, and active statuses.
fn reserve_members<M: Mem>(mem: &mut M) -> Vec<ReserveMember> {
    let chars: u32 = mem.read(CHR_ARRAY);
    let count = mem.read::<i32>(CHR_COUNT).clamp(0, 256).cast_unsigned();
    let extra = ffx_battle::ability::bridge::PARTY_EXTRA.get(mem);
    let mut order = Vec::with_capacity(MAX_RESERVE);
    let mut seen = 0u16;
    for &c in extra.iter().take(MAX_RESERVE) {
        let i = u32::from(c);
        if i < 8 && (seen & (1 << i)) == 0 {
            seen |= 1 << i;
            order.push(i);
        }
    }
    for i in 0..8u32 {
        if (seen & (1 << i)) == 0 {
            order.push(i);
        }
    }
    let mut out = Vec::new();
    for i in order {
        let a = ms_get_chr(&*mem, i);
        let joined = |o: u32| mem.read::<u8>(a.wrapping_add(o));
        if joined(0x10) == 0 || joined(0xdc8) != 0 || joined(0xdcd) != 0 {
            continue;
        }
        let (weapon_model, armour_model) = crate::party_picker::equipped_gear_models(mem, i.to_le_bytes()[0]);
        let mem = &*mem;
        let b = |o: u32| mem.read::<u8>(a.wrapping_add(o));
        let dead = b(0xdcc) != 0;
        let stone = b(0x606) & 4 != 0;
        let mut flags = u8::from(dead);
        flags |= u8::from(stone) << 1;
        flags |= u8::from(b(0x613) != 0) << 2;
        flags |= u8::from(b(0x614) != 0) << 3;
        let chara: u32 = mem.read(a);
        let slot = if chars != 0 && chara >= chars && (chara - chars).is_multiple_of(CHR_SIZE) {
            let n = (chara - chars) / CHR_SIZE;
            if n < count {
                i16::try_from(n).unwrap_or(-1)
            } else {
                -1
            }
        } else {
            -1
        };
        let mut statuses = crate::sensor::read_active_statuses(mem, i);
        statuses.truncate(MAX_RESERVE_STATUSES);
        out.push(ReserveMember {
            index: i.to_le_bytes()[0],
            flags,
            limit: b(0x5bc),
            limit_max: b(0x5bd),
            slot,
            hp: ffx_battle::actor::bridge::ms_get_ram_chr_hp(mem, i).cast_signed(),
            max_hp: ffx_battle::actor::bridge::ms_get_ram_chr_hp_max(mem, i).cast_signed(),
            mp: ffx_battle::actor::bridge::ms_get_ram_chr_mp(mem, i).cast_signed(),
            max_mp: ffx_battle::actor::bridge::ms_get_ram_chr_mp_max(mem, i).cast_signed(),
            statuses,
            weapon_model,
            armour_model,
        });
    }
    out
}

/// The open command list, `None` at level -1 or with none.
fn command_list(mem: &mut impl Mem) -> Option<List> {
    let depth = mem.read::<i8>(BTL_ACTION_DEPTH);
    if depth < 0 {
        return None;
    }
    let w = BTL_LEVELS + u32::from(depth.min(7).cast_unsigned()) * BTL_LEVEL;
    let at: u32 = mem.read(w + 0x20);
    let count = usize::try_from(mem.read::<i16>(w + 0x44).max(0)).unwrap_or(0).min(LIST_CELLS);
    let actor = u32::from(mem.read::<i16>(w + 8).cast_unsigned() & 0xff);
    // the row's parts: the first that draws a number
    let parts = mem.read::<i16>(w + 0x28).clamp(0, 16).cast_unsigned();
    let value = (0..u32::from(parts))
        .map(|k| mem.read::<u8>(w + 0x2d + 2 * k))
        .find(|p| matches!(p, 2 | 4 | 5 | 6))
        .unwrap_or(0);
    let zeros = mem.read::<i16>(w + 0x2a) == 1;
    let mut cells = Vec::with_capacity(count);
    for k in 0..count {
        #[allow(clippy::cast_possible_truncation)] // at most LIST_CELLS
        let id: u16 = if at == 0 { 0xff } else { mem.read(at.wrapping_add(2 * k as u32)) };
        if id == 0xff {
            cells.push(Cell { id, usable: -4, value: None, overdrive: false, gear: 0 });
            continue;
        }
        let usable = command_use(mem, actor, u32::from(id));
        let value = if usable == -4 {
            None
        } else {
            cell_value(mem, value, actor, u32::from(id))
                .filter(|&n| n.cast_signed() > 0 || zeros)
        };
        let record = ffx_battle::stat::bridge::ms_get_com_data(mem, u32::from(id), 0);
        let overdrive = record != 0 && mem.read::<u8>(record.wrapping_add(0x26)) != 0;
        cells.push(Cell {
            id,
            usable: i8::try_from(usable.clamp(-128, 127)).unwrap_or(-1),
            value,
            overdrive,
            gear: gear_record(mem, id),
        });
    }
    let byte = |v: i16| u8::try_from(v.clamp(0, 255)).unwrap_or(0);
    let cursor: i16 = mem.read(w + 0x42);
    let compare = compare(mem, actor, cursor, &cells);
    Some(List {
        depth,
        kind: mem.read(w + 2),
        window: byte(mem.read::<i16>(w + 6)),
        page: if depth >= 1 { byte(mem.read::<i16>(BTL_LEVELS + BTL_LEVEL + 6)) } else { 0 },
        actor: actor.to_le_bytes()[0],
        columns: byte(mem.read::<i16>(w + 0x38)),
        rows: byte(mem.read::<i16>(w + 0x3a)),
        first: mem.read(w + 0x40),
        cursor,
        value,
        cells,
        compare,
    })
}

/// The game's live target lists while a target pick is open (`kind == 1`,
/// matching `ffx-state`'s `BattleTarget::open`).
fn target_lists(mem: &impl Mem) -> Option<TargetLists> {
    let depth = mem.read::<i8>(BTL_ACTION_DEPTH);
    if depth < 0 {
        return None;
    }
    let w = BTL_LEVELS + u32::from(depth.min(7).cast_unsigned()) * BTL_LEVEL;
    if mem.read::<u8>(w + 2) != 1 {
        return None;
    }
    let mode = u8::try_from(mem.read::<u32>(TARGET_MODE).min(u32::from(u8::MAX))).unwrap_or(0);
    let party_count = usize::from(mem.read::<u16>(TARGET_PARTY_COUNT)).min(MAX_PARTY_TARGETS);
    let monster_count = usize::from(mem.read::<u16>(TARGET_MONSTER_COUNT)).min(MAX_MONSTER_TARGETS);
    let party = (0..party_count)
        .map(|k| mem.read::<u32>(TARGET_PARTY_LIST + 4 * u32::try_from(k).unwrap_or(0)))
        .collect();
    let monsters = (0..monster_count)
        .map(|k| mem.read::<u32>(TARGET_MONSTER_LIST + 4 * u32::try_from(k).unwrap_or(0)))
        .collect();
    Some(TargetLists { mode, party, monsters })
}

/// The view of the game's memory now. `overkills` is carried from update to
/// update of one battle, except its steals (lane B430), which stay through the
/// results screen: the game shows that screen once its battle state is gone
/// (`STATUS` 0, no actors or no CTB), so the early-out below hands out an empty
/// view with the steals still in it, and a battle that begins after the game
/// was out of one for [`NEW_BATTLE_AFTER`] updates or more starts without them.
pub fn read<S: Source>(source: &S, update: u32, overkills: &mut Overkills) -> View {
    let mut mem = Overlay::new(source);
    let top = CHR_TOP.get(&mem);
    let status = STATUS.get(&mem);
    if status == 0 || top == 0 || mem.read::<u32>(CTB_BASE) == 0 {
        // a steal calculated before the battle state was gone still shows on the results
        take_pending(overkills);
        if overkills.stolen.is_empty() {
            *overkills = Overkills::default();
        } else {
            overkills.leave_battle();
        }
        return View {
            update,
            growth: growth(&mut mem),
            gear: gear(&mut mem),
            kana: mem.read::<u32>(SAVE_MENU) & 8 != 0,
            water: water(&mem, false),
            stolen: overkills.stolen,
            ..View::default()
        };
    }
    // a battle after a longer gap (the results, then the field) is a new one; a shorter one keeps its steals
    if std::mem::take(&mut overkills.out_of_battle) >= NEW_BATTLE_AFTER {
        *overkills = Overkills::default();
    }
    take_pending(overkills);
    let battle_active = status == 1;
    for i in FIRST_MONSTER..ACTORS {
        let a = ms_get_chr(&mem, i);
        let bit = 1u32 << i;
        if mem.read::<u8>(a.wrapping_add(0xf5f)) == 0 {
            overkills.seen &= !bit;
        } else if overkills.seen & bit == 0 {
            overkills.seen |= bit;
            overkills.count = overkills.count.saturating_add(1);
            let loot: u32 = mem.read(a.wrapping_add(0xf88));
            if loot != 0 {
                let plain = u32::from(mem.read::<u16>(loot.wrapping_add(2)));
                let over = u32::from(mem.read::<u16>(loot.wrapping_add(4)));
                overkills.ap = overkills.ap.saturating_add(over.saturating_sub(plain));
            }
        }
    }
    let set = MENU_COMMAND_SET.get(&mem) != 0;
    let menu = MENU_COMMAND.ptr(&mem).addr;
    let menu_action = action(&mem, menu);
    let running = {
        let n = i32::from(COMMAND_CUE_COUNT.get(&mem)).clamp(0, 0x3e).cast_unsigned();
        let cue = COMMAND_CUE.ptr(&mem).addr;
        (0..n)
            .map(|k| cue + k * CUE_SIZE)
            .find(|&e| mem.read::<u8>(e + 4) != 0)
            .map_or(Action::NONE, |e| action(&mem, e))
    };
    let mut battlers = battlers(&mut mem);
    let left_started = profile::start();
    // in an overlay of its own too: the check fills a reset gauge in, as the game's does when it asks
    {
        let mut check = Overlay::new(source);
        let lists = ffx_battle::misc::bridge::ITEM_MEM2.get(&check) != 0;
        for x in battlers.iter_mut().filter(|x| lists && u32::from(x.index) < FIRST_MONSTER) {
            let bits = ffx_battle::minor::bridge::ms_check_left_window(&mut check, u32::from(x.index));
            let right = right_page(&mut check, u32::from(x.index));
            x.left = u8::try_from(bits & 3).unwrap_or(0) | u8::from(right) << 2;
        }
    }
    let growth = growth(&mut mem);
    let gear = gear(&mut mem);
    let kana = mem.read::<u32>(SAVE_MENU) & 8 != 0;
    let ctb_hidden = mem.read::<u32>(CTB_HIDDEN) == 1;
    let window_targets = mem.read::<u32>(CTB_WINDOW_MASK);
    let cursor_type = PAD_ORIENTATION.get(&mem).cast_unsigned();
    let window = window(&mem);
    profile::add(profile::LEFT, left_started);
    // in an overlay of its own: the checks' lists and locals stay out of the order's ports
    let list_started = profile::start();
    let command_list = if battle_active { command_list(&mut Overlay::new(source)) } else { None };
    let targets = if battle_active { target_lists(&mem) } else { None };
    let swap_actor = command_list
        .as_ref()
        .map_or(0xff, |l| u32::from(l.actor));
    let swap = if battle_active && swap_actor < FIRST_MONSTER {
        swap_status(&mut Overlay::new(source), swap_actor)
    } else {
        SWAP_UNAVAILABLE
    };
    // lane B284: in an overlay of its own (`MsGetSaveWeapon` takes the memory mutably)
    let reserve = if battle_active { reserve_members(&mut Overlay::new(source)) } else { Vec::new() };
    // lane B189: the summon list's aeons, in an overlay of their own (the command checks' locals)
    let aeons = command_list
        .as_ref()
        .and_then(crate::aeon_preview::summon_cells)
        .map(|cells| crate::aeon_preview::read_cached(&mut Overlay::new(source), &cells, &mut overkills.aeon_cache));
    // lane B374: the gil window's digits (Bribe, Spare Change, Pay)
    let gil = command_list.as_ref().and_then(|l| gil_input(&mem, l));
    profile::add(profile::LIST, list_started);
    // the order as it stands: the port without the menu command
    MENU_COMMAND_SET.set(&mut mem, 0);
    let turns = list(&mut mem);
    let (preview_turns, preview) = if set {
        let mut with = Overlay::new(source);
        let rank = ffx_battle::command::bridge::ms_calc_cost_ctb(&mut with, menu);
        let turns = list(&mut with);
        (
            turns,
            Some((menu_action, u8::try_from(rank).unwrap_or(u8::MAX))),
        )
    } else {
        (turns, None)
    };
    View {
        update,
        in_battle: true,
        ctb_hidden,
        window_targets,
        battlers,
        turns,
        preview_turns,
        window,
        preview,
        acting: running,
        overkills: overkills.count,
        overkill_ap: overkills.ap,
        growth,
        gear,
        kana,
        list: command_list,
        battle_active,
        targets,
        water: water(&mem, true),
        cursor_type,
        swap_status: swap,
        reserve,
        spoil_models: spoil_models(&mem),
        aeons,
        scene: ffx_battle::state::bridge::ms_get_battle_scene(&mem),
        gil,
        stolen: overkills.stolen,
    }
}

/// Lane B107: pending battle gear spoil model ids from `g_BtlCountsBattle`
/// (`ffx_battle::reward::bridge::SPOILS`, count at `+0xd2`, up to 8 22-byte
/// records from `+0xfe`, `in_use` at `+2`, `model` u16 at `+0xc`).
fn spoil_models<M: Mem>(mem: &M) -> Vec<u16> {
    use ffx_battle::reward::bridge::{GEAR_RECORD, GEAR_RECORDS, SPOILS};
    let n = i32::from(mem.read::<i8>(SPOILS.wrapping_add(0xd2))).clamp(0, 8).cast_unsigned();
    let mut out = Vec::with_capacity(n as usize);
    for i in 0..n {
        let at = SPOILS.wrapping_add(GEAR_RECORDS).wrapping_add(i * GEAR_RECORD);
        if mem.read::<u8>(at.wrapping_add(2)) == 0 {
            continue;
        }
        let model = mem.read::<u16>(at.wrapping_add(0xc));
        if model != 0 {
            out.push(model);
        }
    }
    out
}

/// [`View::water`]: the battle's flag counts only while a battle runs (it stays
/// set after one).
fn water<M: Mem>(mem: &M, battle: bool) -> u8 {
    let mut bits = 0;
    if battle && mem.read::<i8>(BTL_UNDERWATER) != 0 {
        bits |= WATER_BATTLE;
    }
    if mem.read::<i8>(ATEL_IN_WATER) != 0 {
        bits |= WATER_FIELD;
    }
    if mem.read::<u8>(SAVE_EVENT + 0x28) != 0 {
        bits |= WATER_EVENT;
    }
    if mem.read::<u8>(SAVE_EVENT + 0x29) != 0 {
        bits |= WATER_MAP;
    }
    bits
}

pub const MAGIC: u32 = u32::from_le_bytes(*b"FXBV");
pub const VERSION: u16 = 6;
const HEADER: usize = 76;
const BATTLER: usize = 104;
const GEAR: usize = 8;
const CELL: usize = 12;
/// Lane B80: a piece of the gear comparison, and the block (4 bytes, then
/// the selected piece and the worn one).
const PIECE: usize = 20;
const COMPARE: usize = 4 + 2 * PIECE;

/// The view as bytes (little-endian; `native/include/ffx_unity_battle.h`).
#[must_use]
pub fn encode(v: &View) -> Vec<u8> {
    let (action, rank) = v.preview.unwrap_or((Action::NONE, 0));
    let target_words = v.targets.as_ref().map_or(0, |t| {
        t.party.len().min(MAX_PARTY_TARGETS) + t.monsters.len().min(MAX_MONSTER_TARGETS)
    });
    let mut b = Vec::with_capacity(
        HEADER
            + BATTLER * v.battlers.len()
            + 8 * TURNS
            + 12 * 18
            + 4 * WINDOW_ROWS
            + GEAR * v.gear.len()
            + CELL * v.list.as_ref().map_or(0, |l| l.cells.len())
            + COMPARE
            + 4 * target_words,
    );
    b.extend(MAGIC.to_le_bytes());
    b.extend(VERSION.to_le_bytes());
    b.extend((HEADER as u16).to_le_bytes());
    b.extend(v.update.to_le_bytes());
    b.push(u8::from(v.in_battle));
    b.push(u8::from(v.preview.is_some()));
    b.push(action.actor);
    b.push(rank);
    b.extend(action.targets.to_le_bytes());
    b.extend(action.command.to_le_bytes());
    b.push(v.acting.actor);
    b.push(u8::from(v.ctb_hidden));
    b.extend(v.acting.targets.to_le_bytes());
    b.extend(v.acting.command.to_le_bytes());
    b.push(u8::try_from(v.battlers.len()).unwrap_or(0));
    b.push(TURNS as u8);
    b.extend(v.overkills.to_le_bytes());
    b.extend(u16::try_from(v.gear.len()).unwrap_or(0).to_le_bytes());
    b.extend(v.overkill_ap.to_le_bytes());
    b.push(BATTLER as u8);
    b.push(u8::try_from(v.growth.len()).unwrap_or(0));
    b.push(u8::from(v.kana));
    b.push(GEAR as u8);
    b.extend(v.window_targets.to_le_bytes());
    // byte 49 (lane B49): 0x80 | the target window's key layout; byte 50 (lane R8): 0x80 | the water bits;
    // byte 51 (lane B85): 0x80 | party swap availability (0 from an older library: not known)
    b.extend([
        WINDOW_ROWS as u8,
        0x80 | (v.cursor_type & 3),
        0x80 | v.water,
        0x80 | (v.swap_status & 0x7f),
    ]);
    let empty = List::default();
    let list = v.list.as_ref().unwrap_or(&empty);
    b.extend([
        u8::from(v.list.is_some()),
        list.depth.cast_unsigned(),
        list.kind,
        list.window,
        list.actor,
        list.columns,
        list.rows,
        list.value,
    ]);
    b.extend(list.first.to_le_bytes());
    b.extend(list.cursor.to_le_bytes());
    b.extend(u16::try_from(list.cells.len()).unwrap_or(0).to_le_bytes());
    b.extend([CELL as u8, list.page]);
    // version 4 (lane B80): gear comparison block after the cells; byte 71 (version 6, lane B85): reserve member count
    let reserve_count = v.reserve.len().min(MAX_RESERVE);
    #[allow(clippy::cast_possible_truncation)] // clamped to MAX_RESERVE
    b.extend([u8::from(list.compare.is_some()), COMPARE as u8, PIECE as u8, reserve_count as u8]);
    // version 5 (lane B92): the game's live target lists and active-battle bit
    let (p_count, m_count, t_mode, t_flags) = match &v.targets {
        Some(t) => (
            u8::try_from(t.party.len().min(MAX_PARTY_TARGETS)).unwrap_or(0),
            u8::try_from(t.monsters.len().min(MAX_MONSTER_TARGETS)).unwrap_or(0),
            t.mode,
            1u8 | (u8::from(v.battle_active) << 1),
        ),
        None => (0, 0, 0, u8::from(v.battle_active) << 1),
    };
    b.extend([p_count, m_count, t_mode, t_flags]);
    debug_assert_eq!(b.len(), HEADER);
    for x in &v.battlers {
        let start = b.len();
        b.extend([x.index, x.flags, x.icon_type, x.icon_number]);
        b.extend(x.id.to_le_bytes());
        b.extend(x.slot.to_le_bytes());
        let n = x.name.len().min(NAME_BYTES);
        b.extend([x.ctb, n as u8, x.tick, x.extra_flags]);
        b.extend(&x.name[..n]);
        b.resize(start + 12 + NAME_BYTES, 0);
        b.extend([x.limit, x.limit_max, x.left, u8::from(x.head.is_some())]);
        let h = x.head.unwrap_or(Head::at([0.0; 3], 0.0));
        for v in [h.head[0], h.head[1], h.head[2], h.feet] {
            b.extend(v.to_le_bytes());
        }
        b.extend(x.status_mask.to_le_bytes());
        b.extend(x.overkill_threshold.to_le_bytes());
        b.extend(x.overkill_left.to_le_bytes());
        b.extend([x.doom_counter, x.doom_counter_init]);
        b.extend(x.status_counters);
        b.push(0);
        debug_assert_eq!(b.len(), start + BATTLER);
    }
    for t in v.turns.iter().chain(&v.preview_turns) {
        b.extend([t.actor, 0]);
        b.extend(t.ticks.to_le_bytes());
    }
    for g in &v.growth {
        b.extend(g.next_ap.to_le_bytes());
        b.extend(g.ap.to_le_bytes());
        b.extend([g.levels, g.levels_spent, 0, 0]);
    }
    for t in &v.window {
        b.extend([t.actor, 0]);
        b.extend(t.ticks.to_le_bytes());
    }
    for g in &v.gear {
        b.extend(g.id.to_le_bytes());
        b.extend(g.name.to_le_bytes());
        b.extend([g.in_use, g.flags, g.character, g.worn_by]);
    }
    for c in &list.cells {
        b.extend(c.id.to_le_bytes());
        b.extend([c.usable.cast_unsigned(), u8::from(c.value.is_some()) | u8::from(c.overdrive) << 1]);
        b.extend(c.value.unwrap_or(0).to_le_bytes());
        b.extend(c.gear.to_le_bytes());
    }
    if let Some(c) = &list.compare {
        let flags = u8::from(c.selected.is_some()) | u8::from(c.worn.is_some()) << 1 | u8::from(c.on_worn()) << 2;
        b.extend([c.armor, flags, 0, 0]);
        for p in [c.selected, c.worn] {
            let p = p.unwrap_or_default();
            b.extend(p.id.to_le_bytes());
            b.extend([p.armor, p.formula]);
            b.extend(p.name.to_le_bytes());
            b.extend([p.power, p.crit, p.slots, 0]);
            for a in p.abilities {
                b.extend(a.to_le_bytes());
            }
        }
    }
    // version 5 (lane B92): live target masks follow gear comparison
    if let Some(t) = &v.targets {
        for &mask in t.party.iter().take(MAX_PARTY_TARGETS) {
            b.extend(mask.to_le_bytes());
        }
        for &mask in t.monsters.iter().take(MAX_MONSTER_TARGETS) {
            b.extend(mask.to_le_bytes());
        }
    }
    // version 6 (lane B85): reserve party member records follow target masks (last)
    for r in v.reserve.iter().take(reserve_count) {
        let status_count = r.statuses.len().min(MAX_RESERVE_STATUSES);
        b.extend([r.index, r.flags, r.limit, r.limit_max]);
        b.extend(r.slot.to_le_bytes());
        #[allow(clippy::cast_possible_truncation)] // clamped to MAX_RESERVE_STATUSES
        b.extend([status_count as u8, 0]);
        b.extend(r.hp.to_le_bytes());
        b.extend(r.max_hp.to_le_bytes());
        b.extend(r.mp.to_le_bytes());
        b.extend(r.max_mp.to_le_bytes());
        for st in r.statuses.iter().take(status_count) {
            let n = st.len().min(u8::MAX as usize);
            #[allow(clippy::cast_possible_truncation)]
            b.push(n as u8);
            b.extend_from_slice(&st[..n]);
        }
    }
    b
}

/// Lane B107: the most pending gear spoil model ids [`spoil_models_into`] hands out
/// (`g_BtlCountsBattle` keeps eight gear records).
pub const MAX_SPOIL_MODELS: usize = 8;

/// Lane B107: [`View::spoil_models`] for `ffxu_battle_spoil_models`, kept out of the
/// "FXBV" bytes so no other lane's header byte or tail is shared: at most
/// [`MAX_SPOIL_MODELS`] ids (`0x4000 | n`, little-endian) into `out`, nothing outside a
/// battle. Returns how many were written; allocates nothing (it runs each battle update).
#[must_use]
pub fn spoil_models_into(v: &View, out: &mut [u16; MAX_SPOIL_MODELS]) -> usize {
    let mut n = 0;
    for &model in v.spoil_models.iter().take(MAX_SPOIL_MODELS) {
        out[n] = model.to_le();
        n += 1;
    }
    n
}

/// Lane B284: the most characters [`reserve_gear_into`] hands out (party members `0..8`).
pub const RESERVE_GEAR_CHARACTERS: usize = 8;

/// Lane B284: the reserve members' equipped gear for `ffxu_battle_reserve_gear`, kept out of the "FXBV" bytes like
/// [`spoil_models_into`]: `out[2 * c]` is character `c`'s weapon model id and `out[2 * c + 1]` its armour's
/// (`0x4000 | n`, little-endian), 0 for a character not in reserve now or wearing nothing there. Returns how many
/// reserve members were written; allocates nothing.
#[must_use]
pub fn reserve_gear_into(v: &View, out: &mut [u16; 2 * RESERVE_GEAR_CHARACTERS]) -> usize {
    out.fill(0);
    let mut n = 0;
    for r in &v.reserve {
        let c = usize::from(r.index);
        if c < RESERVE_GEAR_CHARACTERS {
            out[2 * c] = r.weapon_model.to_le();
            out[2 * c + 1] = r.armour_model.to_le();
            n += 1;
        }
    }
    n
}

/// Lane B430: [`View::stolen`] for `ffxu_battle_stolen`, kept out of the "FXBV" bytes so no other
/// lane's header byte or tail is shared: at most [`MAX_STOLEN`] records of
/// [`STOLEN_RECORD`] bytes into `out`, little-endian: `+0` the thief's actor, `+1` the count, `+2`
/// the item id (0 for gil), `+4` the gil (0 for an item). Returns how many were written;
/// allocates nothing (it runs each frame).
#[must_use]
pub fn stolen_into(v: &View, out: &mut [u8; STOLEN_RECORD * MAX_STOLEN]) -> usize {
    for (slot, s) in out.as_chunks_mut::<STOLEN_RECORD>().0.iter_mut().zip(v.stolen.as_slice()) {
        slot[0] = s.actor;
        slot[1] = s.count;
        slot[2..4].copy_from_slice(&s.item.to_le_bytes());
        slot[4..STOLEN_RECORD].copy_from_slice(&s.gil.to_le_bytes());
    }
    v.stolen.as_slice().len()
}

fn newest() -> &'static Mutex<Arc<View>> {
    static V: OnceLock<Mutex<Arc<View>>> = OnceLock::new();
    V.get_or_init(Mutex::default)
}

/// The newest view (empty before the first update).
#[must_use]
pub fn view() -> Arc<View> {
    Arc::clone(&newest().lock().unwrap_or_else(PoisonError::into_inner))
}

/// Registers the observer that reads each update's view on the game
/// `shared` (the boot's, before its entry runs).
/// Whether the battle UI's self-check runs: one of the process's arguments is
/// `--selftest-battle-ui` (whole, or with `=`). Other `--selftest-` options
/// (`--selftest-timeout=60`) alone do not count.
#[must_use]
pub fn self_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref()
            .to_str()
            .is_some_and(|a| a == "--selftest-battle-ui" || a.starts_with("--selftest-battle-ui="))
    })
}

/// A battle runs and its command menu is at its top page (depth 0): the
/// moment the self-check's full gauge is written.
#[must_use]
pub fn first_turn_menu<S: Source>(source: &S) -> bool {
    let mem = Overlay::new(source);
    STATUS.get(&mem) != 0 && CHR_TOP.get(&mem) != 0 && mem.read::<i8>(BTL_ACTION_DEPTH) == 0
}

/// Lane B310: forced battle wins are allowed only in development builds
/// (latched at start via `ffxu_enable_dev_battle_win`).
pub const fn check_win_battle_allowed(dev_allowed: bool) -> Result<(), &'static str> {
    if dev_allowed {
        Ok(())
    } else {
        Err("battle win refused: development builds only")
    }
}

/// Developer shortcut (lane B92, gated by lane B310): ends the active battle as a
/// victory through the game's own end-of-battle path
/// (`Native_7034_BtlSetEndForced(2)`): sets `END_FORCED` (`0x0112_c9f1`) to 2
/// (normal victory) and advances `STATUS` (`0x0112_a8e0`) from 1 to 2, letting
/// `MsBattleProcess_Status` run the game's normal end sequence
/// (sound/camera/effect waits, victory poses, results, and
/// `AtelBattleEndCallback`). Never edits HP or actor records. Refused outside
/// development builds (`!dev_allowed`) or outside an active battle
/// (`STATUS != 1`).
pub fn win_battle(mem: &mut impl Mem, dev_allowed: bool) -> Result<String, String> {
    check_win_battle_allowed(dev_allowed)?;
    let status = STATUS.get(mem);
    if status == 0 {
        return Err("battle win refused: not in a battle".into());
    }
    if status != 1 {
        return Err(format!(
            "battle win refused: battle is not active (status {status})"
        ));
    }
    ffx_battle::menu::bridge::END_FORCED.set(mem, 2);
    STATUS.set(mem, 2);
    Ok("battle win: ended through game end-of-battle path (END_FORCED=2)".into())
}

/// `--selftest-wipe` (lane B565): a planted party wipe, and nothing else. A
/// normal self-test does not pass this, so a stray lose request cannot end a
/// real battle.
#[must_use]
pub fn selftest_wipe_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref()
            .to_str()
            .is_some_and(|s| s == "--selftest-wipe" || s.starts_with("--selftest-wipe="))
    })
}

/// Developer shortcut (lane B565): ends the active battle as the party falling,
/// through the game's own end-of-battle path (`END_FORCED` 1, the party fell).
/// The battle's closing then sets `END_GAME_OVER`, which is load code 11 while
/// the battle flag is still up, so a self-test's game-over watch fails at once
/// instead of sitting out its run limit. Never edits HP or actor records.
/// Refused outside development builds or outside an active battle (`STATUS != 1`).
/// A scripted battle's camera (`CAMERA_STATE`) keeps every end step from running,
/// as [`leave_battle`] notes; the wipe is throwing the battle away, so it
/// releases that camera the same way.
///
/// The caller asks again until the battle's flag drops, so this lands once and
/// only on a battle the game can close. Refused, as [`leave_battle`] is, while a
/// command is queued or damage numbers are up: the game's end step 2
/// (`MsBattleProcess_Status`) waits for both, and only step 1 runs the command
/// queue, so a wipe written then would hold the battle at `STATUS` 2 for good
/// with no game over to see. Refused too once this battle's end is forced
/// (`END_FORCED`, `END_GAME_OVER`): the game's own end may put `STATUS` back to 1
/// (a summoner's dismissal, battle_end step 2), and a second wipe there would
/// cut across it.
pub fn lose_battle(mem: &mut impl Mem, dev_allowed: bool) -> Result<String, String> {
    use ffx_battle::battle_end::bridge::END_GAME_OVER;
    use ffx_battle::menu::bridge::END_FORCED;
    check_win_battle_allowed(dev_allowed)?;
    let status = STATUS.get(mem);
    if status == 0 {
        return Err("battle lose refused: not in a battle".into());
    }
    if status != 1 {
        return Err(format!(
            "battle lose refused: battle is not active (status {status})"
        ));
    }
    if END_FORCED.get(mem) != 0 || END_GAME_OVER.get(mem) != 0 {
        return Err("battle lose refused: this battle's end is already forced".into());
    }
    if COMMAND_CUE_COUNT.get(mem) != 0 || ffx_battle::minor::bridge::NUMBERS_SHOWN.get(mem) != 0 {
        return Err(
            "battle lose refused: the battle is busy (a command or its numbers); ask again".into(),
        );
    }
    ffx_battle::atel::bridge::CAMERA_STATE.set(mem, 0);
    END_FORCED.set(mem, 1);
    STATUS.set(mem, 2);
    Ok("battle lose: party fell through the game's end-of-battle path (END_FORCED=1)".into())
}

/// Lane B148 (load anywhere): ends the active battle as an escape through the
/// game's own end-of-battle path, so that a save can be loaded from a battle:
/// `END_FORCED` (`0x0112_c9f1`) 3 (the end status of an escape: no results,
/// no game over) and `STATUS` 1 to 2, as [`win_battle`] does for a victory.
/// The battle's closing then runs as after a flee and the field comes back,
/// where the load takes over. Never edits HP or actor records. Refused outside
/// a battle; a battle already ending (status 2, then 0x17..=0x21, ffx-battle's
/// `battle_end`) is left to end; a battle still opening (its read and start
/// steps 3..=0x16 and 0x22, ffx-battle's `read`, which reach 1 once the opening
/// message, transition and reads are done) is left alone and reported "not
/// started yet", so the caller asks again. An active battle with a command
/// queued or damage numbers up is also left for now ("busy"): the game's end
/// step 2 waits for both to clear, but only step 1 runs the command queue
/// (`MsBattleProcess_Order`), so ending then would hold the battle at 2.
/// A battle script's camera (`CAMERA_STATE`, set by a scripted battle such as
/// a tutorial and cleared by its own native `0x703d`) keeps every end step
/// from running (`MsBattleCanProgress`); the battle being thrown away for a
/// load, the leave releases it as `0x703d` does, when it ends the battle and
/// while the battle is ending.
pub fn leave_battle(mem: &mut impl Mem) -> Result<String, String> {
    use ffx_battle::atel::bridge::CAMERA_STATE;
    use ffx_battle::battle_end::bridge::END_GAME_OVER;
    use ffx_battle::menu::bridge::END_FORCED;
    let status = STATUS.get(mem);
    if status != 0 && (END_GAME_OVER.get(mem) != 0 || END_FORCED.get(mem) == 1) {
        return Err("battle leave refused: battle is in game over".into());
    }
    let busy = COMMAND_CUE_COUNT.get(mem) != 0 || ffx_battle::minor::bridge::NUMBERS_SHOWN.get(mem) != 0;
    match status {
        0 => Err("battle leave refused: not in a battle".into()),
        1 if busy => {
            Ok("battle leave: the battle is busy (a command or its numbers); ask again".into())
        }
        1 => {
            let camera = CAMERA_STATE.get(mem);
            CAMERA_STATE.set(mem, 0);
            END_FORCED.set(mem, 3);
            STATUS.set(mem, 2);
            Ok(format!(
                "battle leave: ended as an escape through the game's end-of-battle path (END_FORCED=3; script camera {camera} released)"
            ))
        }
        // If step 2 inserted a dismissal command (e.g. Magus Sisters, battle_end.rs) and
        // END_FORCED=3 bounced STATUS back to 2 before it drained, resume step 1 so the cue drains.
        2 if END_FORCED.get(mem) == 3 && busy => {
            END_FORCED.set(mem, 0);
            STATUS.set(mem, 1);
            Ok("battle leave: resuming step 1 to drain a queued command; ask again".into())
        }
        s @ (2 | 0x17..=0x21) => {
            let holds = end_holds(mem);
            if CAMERA_STATE.get(mem) != 0 {
                CAMERA_STATE.set(mem, 0);
                return Ok(format!("battle leave: the battle is ending (status {s}); its script camera released ({holds})"));
            }
            Ok(format!("battle leave: the battle is already ending (status {s}; {holds})"))
        }
        s => Ok(format!("battle leave: the battle has not started yet (status {s}); ask again")),
    }
}

/// Lane B434: what [`force_end_rule`] needs of the battle: the game's own
/// gates for a soft reset ending it (`MsCheckSoftResetOk`, `0x00792e80`,
/// ffx-battle process.rs:135), all readable from memory, but the voice check,
/// which the end steps wait out themselves.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct ForceEndPlace {
    /// `STATUS`: 1 while the battle runs.
    pub status: i8,
    /// A battle game over is under way (`END_GAME_OVER` or `END_FORCED` 1).
    pub game_over: bool,
    /// `END_KIND` already set (a soft reset or an earlier forced end).
    pub end_kind: i8,
    /// `MsBtlReadCueLevel`: a file read is queued.
    pub read_cue: u8,
    /// `MsSEPtransAmount`: sound effects in transfer.
    pub sep_trans: u32,
    /// `RESET_WAIT` / `RESET_WAIT2`: the battle asked soft resets to wait.
    pub reset_wait: bool,
    /// `MsStoneEffectCheck`: a petrify shatter runs.
    pub stone: i32,
    /// `MsEffectCheck`: actors in a motion phase (`+0xdfb`).
    pub effects: u32,
    /// Host updates the battle's command state has held still
    /// (`summon_trace::still_updates`): no cue, number, actor command,
    /// motion, move or turn counter change.
    pub still: u32,
}

/// Lane B434 review: how long a battle's command state must hold still
/// before a load may end it ([`force_end_rule`]): 120 host updates, about
/// 4 s at any game speed (a host update runs more game ticks above ×1). A
/// battle at work (a summon's entrance at ×1, an Overdrive, a long walk)
/// changes it every second or two; the stuck Evrae summon never did.
pub const FORCE_END_STILL_UPDATES: u32 = 120;

/// Lane B434: whether a battle a load could not leave (busy past the
/// frontend's bound: a command that never ends, as the Evrae summon before
/// this lane) may be ended at once through `END_KIND` 5, the end
/// `ms_battle_process` takes the same update for a soft reset (6) or the
/// debug forced end (5): `END_STEPS`, `MsBattleFree` and
/// `AtelBattleEndCallback`, whose kind 5 goes back to the field
/// (`battle_end_queue`; 6 would close the window, `PostReset`). Allowed only
/// while the battle runs (status 1), not in game over, not already ending, and
/// when the game's own soft-reset gates are clear; else the reason.
pub fn force_end_rule(p: ForceEndPlace) -> Result<(), &'static str> {
    if p.status != 1 {
        return Err("the battle is not running (opening, ending or none)");
    }
    if p.game_over {
        return Err("the battle is in game over");
    }
    if p.end_kind != 0 {
        return Err("the battle is already ending");
    }
    if p.read_cue != 0 {
        return Err("a battle file read is queued");
    }
    if p.sep_trans != 0 {
        return Err("sound effects are in transfer");
    }
    if p.reset_wait {
        return Err("the battle holds soft resets");
    }
    if p.stone != 0 {
        return Err("a petrify shatter runs");
    }
    if p.effects != 0 {
        return Err("an effect motion runs");
    }
    if p.still < FORCE_END_STILL_UPDATES {
        return Err("the battle is still at work (its commands moved lately)");
    }
    Ok(())
}

/// Lane B434: ends the running battle at once through `END_KIND` 5 when
/// [`force_end_rule`] allows it (called at the frame boundary, before the
/// battle's next update; `still`: `summon_trace::still_updates`). The line to
/// log, or why it is refused.
pub fn force_end_battle(mem: &mut impl Mem, still: u32) -> Result<String, String> {
    use ffx_battle::battle_end::bridge::{END_GAME_OVER, END_KIND};
    use ffx_battle::menu::bridge::END_FORCED;
    use ffx_battle::process::bridge::{RESET_WAIT, RESET_WAIT2};
    use ffx_battle::state::bridge::{READ_CUE_LEVEL, SEP_TRANS, STONE_EFFECT};
    let [a, b] = STONE_EFFECT.get(mem);
    let place = ForceEndPlace {
        status: STATUS.get(mem),
        game_over: END_GAME_OVER.get(mem) != 0 || END_FORCED.get(mem) == 1,
        end_kind: END_KIND.get(mem),
        read_cue: READ_CUE_LEVEL.get(mem),
        sep_trans: SEP_TRANS.get(mem),
        reset_wait: RESET_WAIT.get(mem) != 0 || RESET_WAIT2.get(mem) != 0,
        stone: i32::from(a) + i32::from(b),
        effects: ffx_battle::minor::bridge::ms_effect_check(mem),
        still,
    };
    force_end_rule(place).map_err(|why| format!("battle force end refused: {why}"))?;
    let holds = end_holds(mem);
    END_KIND.set(mem, 5);
    Ok(format!("battle force end: END_KIND 5 set; the battle frees and returns to the field this update ({holds})"))
}

/// What holds the game's end steps (for the leave's log line): the command
/// queue and damage numbers step 2 waits on, and the gates of
/// `MsBattleCanProgress` (ffx-battle `process`), which keep the end steps from
/// running at all.
fn end_holds(mem: &impl Mem) -> String {
    use ffx_battle::process::bridge::{HIT_MOTION, PAUSE};
    format!(
        "cue {} numbers {} pause {} hit {} turn-end {} messages {} camera {} limit {} stone {} hold {} end-fade {}",
        COMMAND_CUE_COUNT.get(mem),
        ffx_battle::minor::bridge::NUMBERS_SHOWN.get(mem),
        PAUSE.get(mem),
        HIT_MOTION.get(mem),
        ffx_battle::action::bridge::TURN_END_ACTOR.get(mem).cast_signed(),
        ffx_battle::state::bridge::MESSAGE_CUE_COUNT.get(mem),
        ffx_battle::atel::bridge::CAMERA_STATE.get(mem),
        ffx_battle::flow::bridge::LIMIT_LEARNT.get(mem),
        ffx_battle::state::bridge::STONE_EFFECT.get(mem)[0],
        ffx_battle::parse::bridge::COMMAND_HOLD.get(mem),
        ffx_battle::battle_end::bridge::END_FADE.get(mem),
    )
}

/// The self-check's full Overdrive gauge (lane B21, the Overdrive proof): sets
/// actor `actor`'s gauge (`+0x5bc`, `MsGetChrLimitGauge`) to its full mark
/// (`+0x5bd`, `MsGetChrLimitGaugeMax`), as ffx-rust's
/// `tools/replays/battle-overdrive.txt` does (`writep 0x011334d4 0x5bc 64`)
/// for the same proof. No developer save has a full gauge. Refused (with
/// the reason) unless `self_check` (see [`self_check_running`]), outside a
/// battle, for a monster, or with no full mark; else the line to log, with
/// the actor and both values.
pub fn fill_gauge_for_self_check(
    mem: &mut impl Mem,
    self_check: bool,
    actor: u32,
) -> Result<String, String> {
    if !self_check {
        return Err("full Overdrive gauge refused: no self-check is running".into());
    }
    if actor >= FIRST_MONSTER {
        return Err(format!("full Overdrive gauge refused: actor {actor} is not a party member"));
    }
    if STATUS.get(mem) == 0 || CHR_TOP.get(mem) == 0 {
        return Err("full Overdrive gauge refused: no battle runs".into());
    }
    let a = ms_get_chr(mem, actor);
    let (gauge, full) = (mem.read::<u8>(a + 0x5bc), mem.read::<u8>(a + 0x5bd));
    if full == 0 {
        return Err(format!("full Overdrive gauge refused: actor {actor} has no full mark"));
    }
    mem.write(a + 0x5bc, full);
    Ok(format!("full Overdrive gauge for the self-check: actor {actor} gauge {gauge} -> {full} (full mark {full})"))
}

/// Lane B383: whether a summon benchmark/self-check requests full summon intros (`--bench` / `--bench=...` with `--bench-full-summons`).
#[must_use]
pub fn full_summons_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    let (mut bench, mut full) = (false, false);
    for a in args {
        if let Some(s) = a.as_ref().to_str() {
            if s == "--bench" || s.starts_with("--bench=") {
                bench = true;
            } else if s == "--bench-full-summons" {
                full = true;
            }
        }
    }
    bench && full
}

/// Lane B383 (self-checks only): sets `SAVE_MENU` bit `0x800` (Config -> Aeons -> Normal)
/// so developer saves that ship with Short summons play full summon intros (`magic_0162` Shiva,
/// `magic_0533` Anima, etc.). Refused outside `--bench-full-summons`.
pub fn enable_full_summons_for_self_check(
    mem: &mut impl Mem,
    running: bool,
) -> Result<String, String> {
    if !running {
        return Err("full summons refused: --bench-full-summons is not active".into());
    }
    let before = mem.read::<u32>(SAVE_MENU);
    let after = before | 0x800;
    mem.write(SAVE_MENU, after);
    Ok(format!("full summons for the self-check: SAVE_MENU {before:#x} -> {after:#x}"))
}

/// Whether lane B178's weapon-fire self-check runs: one of the process's
/// arguments is `--selftest-torch-bob` or `--selftest-overdrive` (whole, or
/// with `=`). Only they may give gear Firestrike (no developer save has a
/// Firestrike weapon).
#[must_use]
pub fn weapon_fire_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref()
            .to_str()
            .is_some_and(|a| {
                ["--selftest-torch-bob", "--selftest-overdrive"]
                    .iter()
                    .any(|f| a == *f || a.strip_prefix(f).is_some_and(|r| r.starts_with('=')))
            })
    })
}

// `PLY_SAVE` (above): `+0x2d` the equipped weapon's `g_Equipment` slot.
/// `g_Equipment`: 200 records of `0x16` bytes, `+2` in use, `+0xe` four
/// auto-ability words (0xff empty).
const EQUIPMENT: u32 = 0x0113_0f2c;
const EQUIPMENT_RECORD: u32 = 0x16;
const EQUIPMENT_RECORDS: u32 = 200;
/// `a_ability` record 0x1e: Firestrike, whose `+0x11` byte sets `+0x5d9` bit 0,
/// so `MsSetWeaponEffectAttribute` starts the weapon's fire effect 0x3c.
const FIRESTRIKE: u16 = 0x801e;

/// Lane B178 (self-checks only): puts Firestrike on character `chr`'s equipped
/// weapon in the save block, in its first empty ability word (or the last
/// word when all four are used), before a battle starts, as a player with a
/// Firestrike weapon would have it. The game then sets the weapon's fire
/// itself (`MsSetRamChrParam` → `+0x5d9` → effect 0x3c). Refused outside a
/// self-check, for a character beyond the 0x12 save records, with no weapon
/// equipped or an unused record. A weapon that has Firestrike already is left
/// alone. The line to log names the character, the record and the word.
pub fn give_firestrike_for_self_check(mem: &mut impl Mem, self_check: bool, chr: u32) -> Result<String, String> {
    give_ability_for_self_check(mem, self_check, chr, FIRESTRIKE, "Firestrike", "weapon-fire")
}

/// Lane B291 (self-checks only): Capture (`crate::capture::CAPTURE_ABILITY`)
/// on character `chr`'s equipped weapon, the same way as
/// [`give_firestrike_for_self_check`]: no developer save has a Capture
/// weapon, and the capture-helper check needs a battle with one.
pub fn give_capture_for_self_check(mem: &mut impl Mem, self_check: bool, chr: u32) -> Result<String, String> {
    give_ability_for_self_check(mem, self_check, chr, crate::capture::CAPTURE_ABILITY, "Capture", "capture-helper")
}

fn give_ability_for_self_check(
    mem: &mut impl Mem,
    self_check: bool,
    chr: u32,
    ability: u16,
    name: &str,
    check: &str,
) -> Result<String, String> {
    if !self_check {
        return Err(format!("{name} refused: no {check} self-check is running"));
    }
    if chr >= 0x12 {
        return Err(format!("{name} refused: character {chr} has no save record"));
    }
    let save = PLY_SAVE + chr * PLY_SAVE_SIZE;
    let slot = u32::from(mem.read::<u8>(save + 0x2d));
    if slot >= EQUIPMENT_RECORDS {
        return Err(format!("{name} refused: character {chr} has no weapon equipped (slot {slot:#x})"));
    }
    let record = EQUIPMENT + slot * EQUIPMENT_RECORD;
    if mem.read::<u8>(record + 2) == 0 {
        return Err(format!("{name} refused: character {chr}'s weapon record {slot} is not in use"));
    }
    let words: [u16; 4] = std::array::from_fn(|k| mem.read::<u16>(record + 0xe + 2 * k as u32));
    if let Some(k) = words.iter().position(|&w| w == ability) {
        return Ok(format!("{name} for the self-check: character {chr} weapon {slot} has it already (word {k})"));
    }
    let k = words.iter().position(|&w| w == 0 || w == 0xff).unwrap_or(3);
    #[allow(clippy::cast_possible_truncation)] // k < 4
    let at = record + 0xe + 2 * k as u32;
    mem.write(at, ability);
    Ok(format!("{name} for the self-check: character {chr} weapon {slot} word {k} {:#06x} -> {ability:#06x}", words[k]))
}

/// Whether lane B291's capture-helper or lane B375's overhead-badges self-check runs:
/// one of the process's arguments is `--selftest-capture-helper` or `--selftest-overhead-badges`
/// (whole, or with `=`). Only they may give a weapon Capture.
#[must_use]
pub fn capture_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref().to_str().is_some_and(|a| {
            ["--selftest-capture-helper", "--selftest-overhead-badges"]
                .iter()
                .any(|f| a == *f || a.strip_prefix(f).is_some_and(|r| r.starts_with('=')))
        })
    })
}

/// `FFXU_BATTLE_PROFILE=1`: the game-thread cost of [`read`] per update, as a whole and its two
/// parts that call the game's checks (the open list's `TOCheckBtlCommandUse` per cell, the
/// party's `MsCheckLeftWindow`), logged as means and maxima every 60 battle updates (lane B21).
mod profile {
    use std::sync::Mutex;
    use std::sync::OnceLock;
    use std::time::Instant;

    pub const ALL: usize = 0;
    pub const LIST: usize = 1;
    pub const LEFT: usize = 2;

    #[derive(Default)]
    struct Totals {
        updates: u32,
        cells: usize,
        sum: [u128; 3],
        max: [u128; 3],
    }

    fn on() -> bool {
        static ON: OnceLock<bool> = OnceLock::new();
        *ON.get_or_init(|| std::env::var_os("FFXU_BATTLE_PROFILE").is_some())
    }

    fn totals() -> &'static Mutex<Totals> {
        static T: OnceLock<Mutex<Totals>> = OnceLock::new();
        T.get_or_init(Mutex::default)
    }

    pub fn start() -> Option<Instant> {
        on().then(Instant::now)
    }

    pub fn add(part: usize, started: Option<Instant>) {
        let Some(started) = started else { return };
        let nanos = started.elapsed().as_nanos();
        let mut t = totals().lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        t.sum[part] += nanos;
        t.max[part] = t.max[part].max(nanos);
    }

    /// Ends one update; `cells` the open list's cell count (`None` without one).
    pub fn report(cells: Option<usize>) {
        if !on() {
            return;
        }
        let mut t = totals().lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        t.updates += 1;
        t.cells = t.cells.max(cells.unwrap_or(0));
        if t.updates.is_multiple_of(60) {
            let n = u128::from(t.updates);
            eprintln!(
                "FFXU battle profile: updates={} list_cells_max={} read_us mean={} max={} list_us mean={} max={} left_us mean={} max={}",
                t.updates,
                t.cells,
                t.sum[0] / n / 1000,
                t.max[0] / 1000,
                t.sum[1] / n / 1000,
                t.max[1] / 1000,
                t.sum[2] / n / 1000,
                t.max[2] / 1000
            );
            *t = Totals::default();
        }
    }
}

pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Shared> = Arc::downgrade(shared);
    let overkills = Mutex::new(Overkills::default());
    shared.observers.add(Arc::new(move |snap| {
        let Some(shared) = weak.upgrade() else { return };
        let arena = Arc::clone(shared.arena());
        let mut seen = overkills.lock().unwrap_or_else(PoisonError::into_inner);
        let update = snap.update;
        let started = profile::start();
        let read = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read(&arena, update, &mut seen)
        }));
        profile::add(profile::ALL, started);
        profile::report(read.as_ref().ok().and_then(|v| v.list.as_ref()).map(|l| l.cells.len()));
        let v = read.unwrap_or_else(|_| View {
            update,
            ..View::default()
        });
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = Arc::new(v);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;

    /// A sparse fake of the game's memory.
    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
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
    const TABLE: u32 = 0x2000_0000;
    const SIZE: u32 = 0xf90;

    /// A battle of two party members and two monsters of one kind. The CTB
    /// base table gives agility `n` a tick of `40 - n`.
    fn battle() -> Fake {
        let m = Fake::default();
        m.put(0x0112_a8e0, &[1]);
        m.u32(0x0113_34d4, TOP);
        m.u32(CTB_BASE, TABLE);
        // one segment, records 0..=254 of one byte from +0x20
        m.put(TABLE, &1u16.to_le_bytes());
        m.put(TABLE + 8, &[0, 0, 254, 0, 1, 0, 0, 0, 0x20, 0, 0, 0]);
        for n in 0..255u32 {
            m.put(TABLE + 0x20 + n, &[40u8.saturating_sub(n as u8 + 1)]);
        }
        for (i, agility, ctb, name) in [
            (0u32, 20u8, 0u8, &b"Hero"[..]),
            (1, 10, 6, b"Mage"),
            (20, 16, 3, b"Wolf"),
            (21, 16, 9, b"Wolf"),
        ] {
            let a = TOP + i * SIZE;
            m.put(a + 0xdc8, &[1]);
            m.put(a + 0xdd2, &[1]);
            m.put(a + 0xdd7, &[1]);
            m.put(a + 0xdd9, &[1]);
            m.put(a + 0x5ac, &[agility]);
            m.put(a + 0x65c, &[ctb]);
            m.put(a + 0x540, name);
            if i >= 20 {
                m.put(a + 0x5c2, &[0x16, (i - 20) as u8]);
                m.put(a + 0xe, &0x1046u16.to_le_bytes());
            }
        }
        m
    }

    #[test]
    fn the_order_is_the_games_and_leaves_its_memory_alone() {
        let m = battle();
        let before = m.0.borrow().clone();
        let v = read(&m, 7, &mut Overkills::default());
        assert!(v.in_battle && v.preview.is_none());
        assert_eq!(v.update, 7);
        // Hero 0, Wolf A 3, Mage 6, Wolf B 9; then each one's tick times rank 3
        let order: Vec<(u8, u16)> = v.turns[..6].iter().map(|t| (t.actor, t.ticks)).collect();
        assert_eq!(
            order,
            [(0, 0), (20, 3), (1, 6), (21, 9), (0, 60), (20, 75)],
            "{order:?}"
        );
        assert_eq!(v.preview_turns, v.turns);
        assert_eq!(*m.0.borrow(), before, "the port wrote into the game");
    }

    #[test]
    fn battlers_carry_their_names_and_the_games_numbering() {
        let v = read(&battle(), 0, &mut Overkills::default());
        let names: Vec<(u8, &[u8], u8, u8)> = v
            .battlers
            .iter()
            .map(|b| (b.index, &b.name[..], b.icon_number, b.tick))
            .collect();
        assert_eq!(
            names,
            [
                (0, &b"Hero"[..], 0, 20),
                (1, b"Mage", 0, 30),
                (20, b"Wolf", 0, 24),
                (21, b"Wolf", 1, 24)
            ]
        );
        assert!(v.battlers.iter().all(|b| b.flags & 0x11 == 0x11));
        assert_eq!(v.battlers[2].id, 0x1046);
    }

    #[test]
    fn a_ko_leaves_the_order_and_haste_shows() {
        let m = battle();
        m.put(TOP + 20 * SIZE + 0xdcc, &[1]);
        m.put(TOP + SIZE + 0x613, &[3]);
        let v = read(&m, 0, &mut Overkills::default());
        assert!(v.turns.iter().all(|t| t.actor != 20));
        assert_eq!(v.battlers[2].flags & 3, 2);
        assert_eq!(v.battlers[1].flags & 4, 4);
        // hasted: half the tick for the turns its counter lasts
        let mage: Vec<u16> = v
            .turns
            .iter()
            .filter(|t| t.actor == 1)
            .map(|t| t.ticks)
            .take(3)
            .collect();
        assert_eq!(mage, [6, 6 + 45, 6 + 90]);
    }

    #[test]
    fn overkills_count_once_and_reset_with_the_battle() {
        let m = battle();
        let loot = 0x3000_0000;
        m.u32(TOP + 20 * SIZE + 0xf88, loot);
        m.put(loot + 2, &[5, 0, 8, 0]);
        let mut seen = Overkills::default();
        assert_eq!(read(&m, 0, &mut seen).overkills, 0);
        m.put(TOP + 20 * SIZE + 0xf5f, &[1]);
        let v = read(&m, 1, &mut seen);
        assert_eq!((v.overkills, v.overkill_ap), (1, 3));
        assert_eq!(read(&m, 2, &mut seen).overkills, 1);
        m.put(0x0112_a8e0, &[0]);
        let v = read(&m, 3, &mut seen);
        assert!(!v.in_battle && v.overkills == 0 && seen == Overkills::default());
    }

    #[test]
    fn the_encoding_matches_the_header() {
        let m = battle();
        // level -1: no command window
        m.put(BTL_ACTION_DEPTH, &[0xff]);
        let mut v = read(&m, 9, &mut Overkills::default());
        v.preview = Some((
            Action {
                actor: 0,
                command: 0x3001,
                targets: 1 << 20,
            },
            3,
        ));
        let b = encode(&v);
        assert_eq!(&b[..4], b"FXBV");
        assert_eq!(u16::from_le_bytes([b[6], b[7]]) as usize, HEADER);
        assert_eq!((b[12], b[13], b[14], b[15]), (1, 1, 0, 3));
        assert_eq!(u32::from_le_bytes(b[16..20].try_into().unwrap()), 1 << 20);
        assert_eq!((b[30], b[31], b[40], b[41]), (4, 32, 104, 18));
        assert_eq!(
            b.len(),
            HEADER + 4 * BATTLER + 8 * TURNS + 12 * 18 + 4 * WINDOW_ROWS
        );
        let wolf = &b[HEADER + 3 * BATTLER..];
        assert_eq!((wolf[0], wolf[2], wolf[3], wolf[9]), (21, 0x16, 1, 4));
        assert_eq!(&wolf[12..16], b"Wolf");
        let turns = &b[HEADER + 4 * BATTLER..];
        assert_eq!((turns[4], turns[6]), (20, 3));
        assert_eq!((b[4], b[34], b[42], b[43], b[48]), (VERSION as u8, 0, 0, 8, 16));
        // no command list open, so no gear comparison (lane B80) or target lists (lane B92) either
        assert_eq!((b[52], b[64], b[66]), (0, 0, CELL as u8));
        assert_eq!(&b[68..72], &[0, COMPARE as u8, PIECE as u8, 0]);
        assert_eq!(&b[72..76], &[0, 0, 0, 2]);
    }

    #[test]
    fn the_water_bits_come_from_the_games_flags_in_and_out_of_battles() {
        let m = battle();
        assert_eq!(encode(&read(&m, 0, &mut Overkills::default()))[50], 0x80);
        m.put(BTL_UNDERWATER, &[1]);
        assert_eq!(read(&m, 1, &mut Overkills::default()).water, WATER_BATTLE);
        m.put(ATEL_IN_WATER, &[1]);
        m.put(SAVE_EVENT + 0x28, &[1, 1]);
        let v = read(&m, 2, &mut Overkills::default());
        assert_eq!(v.water, WATER_BATTLE | WATER_FIELD | WATER_EVENT | WATER_MAP);
        assert_eq!(encode(&v)[50], 0x8f);
        // after the battle the battle's flag stays set in memory but no longer counts
        m.put(0x0112_a8e0, &[0]);
        let v = read(&m, 3, &mut Overkills::default());
        assert!(!v.in_battle);
        assert_eq!(v.water, WATER_FIELD | WATER_EVENT | WATER_MAP);
        assert_eq!(encode(&v)[50], 0x8e);
    }

    #[test]
    fn the_target_windows_key_layout_is_the_games_pad_orientation() {
        let m = battle();
        m.put(BTL_ACTION_DEPTH, &[0xff]);
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(v.cursor_type, 0, "0 until a battle script sets it");
        assert_eq!(encode(&v)[49], 0x80);
        for t in 1..=3u8 {
            m.put(0x0112_c9cd, &[t]);
            let v = read(&m, 0, &mut Overkills::default());
            assert_eq!(v.cursor_type, t);
            assert_eq!(encode(&v)[49], 0x80 | t, "byte 49: set and the layout");
        }
        // outside a battle it is not read
        m.put(0x0112_a8e0, &[0]);
        assert_eq!(read(&m, 0, &mut Overkills::default()).cursor_type, 0);
    }

    #[test]
    fn the_games_own_window_rows_are_read_as_it_arranged_them() {
        let m = battle();
        let rows = 0x3200_0000;
        // two rows in use (actor 20 at 3 ticks, actor 0 at 60), one freed,
        // the rest never set
        m.put(rows, &[1, 20]);
        m.u32(rows + 8, 3);
        m.put(rows + 0x18, &[1, 0]);
        m.u32(rows + 0x18 + 8, 60);
        m.put(rows + 0x30, &[0, 4]);
        for k in 0..3 {
            m.u32(CTB_WINDOW_SLOTS + 4 * k, rows + 0x18 * k);
        }
        let v = read(&m, 0, &mut Overkills::default());
        let seen: Vec<_> = v.window[..4].iter().map(|t| (t.actor, t.ticks)).collect();
        assert_eq!(seen, [(20, 3), (0, 60), (0xff, 0), (0xff, 0)]);
        let b = encode(&v);
        let at = HEADER + 4 * BATTLER + 8 * TURNS + 12 * 18;
        assert_eq!(&b[at..at + 8], [20, 0, 3, 0, 0, 0, 60, 0]);
    }

    #[test]
    fn the_exchange_lists_the_gear_held_only_while_the_spoils_dont_fit() {
        // after the battle (its status cleared), the results screen open
        let m = Fake::default();
        let (list, equipment) = (0x3100_0000, 0x0113_0f2c);
        m.u32(END_GEAR_LIST, list);
        m.u32(END_GEAR_COUNT, 3);
        m.put(list, &[0x02, 0x50, 0x00, 0x50, 0x05, 0x50]);
        // slot 2: a weapon of character 1 that it wears; slot 0: armor nobody
        // wears; slot 5 free
        m.put(equipment + 2 * 22, &[0x34, 0x12, 1, 0, 1, 0, 1]);
        m.put(equipment, &[0x40, 0x00, 1, 4, 3, 1, 0xff]);
        m.put(equipment + 5 * 22 + 6, &[0xff]);
        m.u32(SAVE_MENU, 8);
        let mut seen = Overkills::default();
        assert!(read(&m, 0, &mut seen).gear.is_empty(), "no results screen");
        m.u32(MENU_MAIN_MASK, MENU_BATTLE_END);
        assert!(read(&m, 1, &mut seen).gear.is_empty(), "the spoils fit");
        m.u32(END_GEAR_FULL, 1);
        let v = read(&m, 2, &mut seen);
        assert!(!v.in_battle && v.kana);
        let rows: Vec<_> = v
            .gear
            .iter()
            .map(|g| (g.id, g.name, g.in_use, g.flags, g.character, g.worn_by))
            .collect();
        assert_eq!(
            rows,
            [
                (0x5002, 0x1234, 1, 0, 1, 1),
                (0x5000, 0x0040, 1, 4, 3, 0xff),
                (0x5005, 0, 0, 0, 0, 0xff)
            ]
        );
        let b = encode(&v);
        assert_eq!((b[34], b[42], b[43]), (3, 1, 8));
        // no battlers; the turn lists are always there
        let at = HEADER + 8 * TURNS + 12 * 18 + 4 * WINDOW_ROWS;
        assert_eq!(b.len(), at + 3 * GEAR);
        assert_eq!(&b[at..][..8], [0x02, 0x50, 0x34, 0x12, 1, 0, 1, 1]);
    }

    /// Kernel table `global` of zeroed records (0x40 bytes) for IDs
    /// `0..=0xfff`, at `at`.
    fn kernel_table(m: &Fake, global: u32, at: u32) {
        m.u32(global, at);
        m.put(at, &1u16.to_le_bytes());
        m.put(at + 8, &[0, 0, 0xff, 0x0f, 0x40, 0, 0, 0, 0x20, 0, 0, 0]);
    }

    #[test]
    fn the_gil_window_carries_its_digits_amount_and_most() {
        use ffx_system::tolib::bridge::gil;
        let m = battle();
        kernel_table(&m, 0x0112_a92c, 0x2100_0000);
        kernel_table(&m, 0x0112_a940, 0x2200_0000);
        // Yojimbo's Pay: level 1 is the gil window (kind 0x16) listing one cell, 0x3122
        let w = BTL_LEVELS + BTL_LEVEL;
        let ids = 0x3300_0000;
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.u32(w + 0x20, ids);
        m.put(w + 0x44, &1u16.to_le_bytes());
        m.put(w + 6, &[0x16]);
        m.put(ids, &0x3122u16.to_le_bytes());
        m.put(gil::TOP_DIGIT, &4i16.to_le_bytes());
        m.put(gil::DIGIT, &1i16.to_le_bytes());
        m.u32(gil::OWNED, 76_054);
        m.u32(gil::MOST, 76_054);
        m.u32(gil::AMOUNT, 120);
        m.u32(gil::LEFT, 75_934);
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(
            v.gil,
            Some(GilInput {
                window: 0x16,
                command: 0x3122,
                places: 5,
                digit: 1,
                owned: 76_054,
                most: 76_054,
                amount: 120,
                left: 75_934,
            })
        );
        // Bribe's window (0x15) the same way
        m.put(w + 6, &[0x15]);
        m.put(ids, &0x3121u16.to_le_bytes());
        let g = read(&m, 1, &mut Overkills::default()).gil.expect("Bribe's gil window");
        assert_eq!((g.window, g.command), (0x15, 0x3121));
        // a cursor outside the places is not the window's block yet
        m.put(gil::DIGIT, &5i16.to_le_bytes());
        assert_eq!(read(&m, 2, &mut Overkills::default()).gil, None);
        m.put(gil::DIGIT, &0i16.to_le_bytes());
        // another list, or the target pick after the window, has none
        m.put(w + 6, &[6]);
        assert_eq!(read(&m, 3, &mut Overkills::default()).gil, None);
        m.put(w + 6, &[0x16]);
        m.put(w + 2, &[1]);
        assert_eq!(read(&m, 4, &mut Overkills::default()).gil, None);
    }

    #[test]
    fn the_open_list_carries_its_columns_cells_counts_and_locks() {
        let m = battle();
        kernel_table(&m, 0x0112_a92c, 0x2100_0000);
        kernel_table(&m, 0x0112_a940, 0x2200_0000);
        // the Item list at level 1: two columns, four rows shown, the cursor
        // on the fourth entry; its rows draw a count (part 2) and a label
        let w = BTL_LEVELS + BTL_LEVEL;
        let ids = 0x3300_0000;
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.u32(w + 0x20, ids);
        m.put(w + 0x28, &2u16.to_le_bytes());
        m.put(w + 0x2c, &[0, 2, 0, 0x10]);
        m.put(w + 0x38, &[2, 0, 4, 0]);
        m.put(w + 0x40, &[0, 0, 3, 0, 5, 0]);
        m.put(w + 6, &[6]);
        // potions 12, phoenix downs 3, an empty cell, one with none left,
        // and a command its user has locked (actor 0's bit for 0x3005)
        for (k, id) in [0x2000u16, 0x2001, 0xff, 0x2003, 0x3005].iter().enumerate() {
            m.put(ids + 2 * k as u32, &id.to_le_bytes());
        }
        m.put(0x0113_095c, &[0x00, 0x20, 0x01, 0x20, 0x03, 0x20]);
        m.put(0x0113_0b5c, &[12, 3, 0]);
        m.put(TOP + 0x690, &(1u16 << 5).to_le_bytes());
        let before = m.0.borrow().clone();
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(*m.0.borrow(), before, "the checks wrote into the game");
        let l = v.list.clone().expect("a list is open");
        assert_eq!(
            (l.depth, l.window, l.actor, l.columns, l.rows, l.first, l.cursor, l.value),
            (1, 6, 0, 2, 4, 0, 3, 2)
        );
        let cells: Vec<_> = l.cells.iter().map(|c| (c.id, c.usable >= 0, c.value)).collect();
        assert_eq!(
            cells,
            [
                (0x2000, true, Some(12)),
                (0x2001, true, Some(3)),
                (0xff, false, None),
                (0x2003, true, None),
                (0x3005, false, None)
            ]
        );
        assert_eq!(l.cells[2].usable, -4, "an empty cell is drawn as nothing");
        assert_eq!(l.page, 6, "level 1 is a main page command's own list");
        let b = encode(&v);
        assert_eq!(b[67], 6, "the page at header byte 67");
        assert_eq!(&b[52..60], [1, 1, 0, 6, 0, 2, 4, 2]);
        assert_eq!((u16::from_le_bytes([b[62], b[63]]), u16::from_le_bytes([b[64], b[65]])), (3, 5));
        let at = b.len() - 5 * CELL;
        assert_eq!(&b[at..at + CELL], [0x00, 0x20, b[at + 2], 1, 12, 0, 0, 0, 0, 0, 0, 0]);
        assert_eq!(&b[at + 2 * CELL..at + 3 * CELL], [0xff, 0, 0xfc, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        // lane B28: a list under the right page (level 1 kind 0xd) says so at level 2; the main page has none
        let w2 = BTL_LEVELS + 2 * BTL_LEVEL;
        m.put(w + 6, &[0xd]);
        m.put(w2 + 6, &[7]);
        m.u32(w2 + 0x20, ids);
        m.put(BTL_ACTION_DEPTH, &[2]);
        let l = read(&m, 2, &mut Overkills::default()).list.expect("level 2");
        assert_eq!((l.depth, l.window, l.page), (2, 7, 0xd));
        m.put(BTL_ACTION_DEPTH, &[0]);
        assert_eq!(read(&m, 3, &mut Overkills::default()).list.expect("level 0").page, 0);
        // no level: no list
        m.put(BTL_ACTION_DEPTH, &[0xff]);
        assert!(read(&m, 1, &mut Overkills::default()).list.is_none());
    }

    #[test]
    fn the_full_gauge_is_refused_outside_a_self_check() {
        assert!(!self_check_running(["ffxu", "--devsave=7"]));
        assert!(!self_check_running(["ffxu", "--selftest-timeout=60"]), "another self-test option alone");
        assert!(!self_check_running(["ffxu", "--selftest-save-party=01", "--selftest-battle-uix"]));
        assert!(self_check_running(["ffxu", "--selftest-battle-ui"]));
        assert!(self_check_running(["ffxu", "--selftest-battle-ui=1"]));
        let m = battle();
        m.put(TOP + 0x5bc, &[40, 100]);
        let mut mem = Overlay::new(&m);
        let refused = fill_gauge_for_self_check(&mut mem, false, 0).expect_err("no self-check");
        assert!(refused.contains("no self-check"), "{refused}");
        assert_eq!(mem.read::<u8>(TOP + 0x5bc), 40, "nothing written");
        assert!(fill_gauge_for_self_check(&mut mem, true, FIRST_MONSTER).is_err(), "a monster");
        let line = fill_gauge_for_self_check(&mut mem, true, 0).expect("in a self-check");
        assert!(line.contains("actor 0 gauge 40 -> 100"), "{line}");
        assert_eq!(mem.read::<u8>(TOP + 0x5bc), 100);
        // outside a battle
        let quiet = Fake::default();
        assert!(fill_gauge_for_self_check(&mut Overlay::new(&quiet), true, 0).is_err());
        assert!(!first_turn_menu(&quiet));
    }

    #[test]
    fn firestrike_goes_on_the_equipped_weapons_first_empty_word_only_in_a_self_check() {
        assert!(!weapon_fire_check_running(["ffxu", "--devsave=52", "--battle=18,0,0"]));
        assert!(!weapon_fire_check_running(["ffxu", "--selftest-torch-bobx"]));
        assert!(weapon_fire_check_running(["ffxu", "--selftest-torch-bob=out"]));
        assert!(weapon_fire_check_running(["ffxu", "--selftest-overdrive=auron"]));
        assert!(!weapon_fire_check_running(["ffxu", "--selftest-overdrivex"]));
        let m = Fake::default();
        // save index 3 (Kimahri) wears weapon record 7: Strength +5% and two empty words
        let auron = PLY_SAVE + 3 * PLY_SAVE_SIZE;
        m.put(auron + 0x2d, &[7]);
        let rec = EQUIPMENT + 7 * EQUIPMENT_RECORD;
        m.put(rec + 2, &[1]);
        for (k, w) in [0x8064u16, 0xff, 0xff, 0xff].iter().enumerate() {
            m.put(rec + 0xe + 2 * k as u32, &w.to_le_bytes());
        }
        let mut mem = Overlay::new(&m);
        assert!(give_firestrike_for_self_check(&mut mem, false, 3).is_err(), "no self-check");
        assert_eq!(mem.read::<u16>(rec + 0xe + 2), 0xff, "nothing written outside a self-check");
        let line = give_firestrike_for_self_check(&mut mem, true, 3).expect("in a self-check");
        assert!(line.contains("word 1"), "{line}");
        assert_eq!(mem.read::<u16>(rec + 0xe), 0x8064, "the ability it had is kept");
        assert_eq!(mem.read::<u16>(rec + 0xe + 2), FIRESTRIKE);
        let again = give_firestrike_for_self_check(&mut mem, true, 3).expect("twice");
        assert!(again.contains("already"), "{again}");
        assert_eq!(mem.read::<u16>(rec + 0xe + 4), 0xff, "a second call adds nothing");
        // no weapon equipped, a free record, a character beyond the save
        let wakka = PLY_SAVE + 4 * PLY_SAVE_SIZE;
        m.put(wakka + 0x2d, &[0xff]);
        assert!(give_firestrike_for_self_check(&mut mem, true, 4).is_err());
        let lulu = PLY_SAVE + 5 * PLY_SAVE_SIZE;
        m.put(lulu + 0x2d, &[9]);
        assert!(give_firestrike_for_self_check(&mut mem, true, 5).is_err(), "record 9 not in use");
        assert!(give_firestrike_for_self_check(&mut mem, true, 0x12).is_err());
    }

    #[test]
    fn capture_goes_on_the_weapon_only_in_the_capture_check() {
        assert!(capture_check_running(["ffxu", "--selftest-capture-helper=capture"]));
        assert!(capture_check_running(["ffxu", "--selftest-capture-helper"]));
        assert!(capture_check_running(["ffxu", "--selftest-overhead-badges"]));
        assert!(!capture_check_running(["ffxu", "--selftest-capture-helperx"]));
        assert!(!capture_check_running(["ffxu", "--selftest-torch-bob"]));
        let m = Fake::default();
        let tidus = PLY_SAVE;
        m.put(tidus + 0x2d, &[2]);
        let rec = EQUIPMENT + 2 * EQUIPMENT_RECORD;
        m.put(rec + 2, &[1]);
        for (k, w) in [0x8064u16, 0x8065, 0xff, 0xff].iter().enumerate() {
            m.put(rec + 0xe + 2 * k as u32, &w.to_le_bytes());
        }
        let mut mem = Overlay::new(&m);
        assert!(give_capture_for_self_check(&mut mem, false, 0).is_err(), "no self-check");
        assert_eq!(mem.read::<u16>(rec + 0xe + 4), 0xff, "nothing written outside a self-check");
        let line = give_capture_for_self_check(&mut mem, true, 0).expect("in the check");
        assert!(line.starts_with("Capture") && line.contains("word 2"), "{line}");
        assert_eq!(mem.read::<u16>(rec + 0xe + 4), crate::capture::CAPTURE_ABILITY);
        assert_eq!(mem.read::<u16>(rec + 0xe + 2), 0x8065, "the abilities it had are kept");
        let again = give_capture_for_self_check(&mut mem, true, 0).expect("twice");
        assert!(again.contains("already"), "{again}");
        assert_eq!(mem.read::<u16>(rec + 0xe + 6), 0xff, "a second call adds nothing");
    }

    #[test]
    fn a_full_gauge_offers_the_overdrive_and_a_free_row_the_trigger() {
        let m = battle();
        kernel_table(&m, 0x0112_a92c, 0x2100_0000);
        kernel_table(&m, 0x0112_a940, 0x2200_0000);
        // actor 0's specials page: Swordplay (costs gauge), then an empty row, then Pincer Attack (free)
        let mem2 = 0x3400_0000u32;
        let swordplay = ffx_battle::stat::bridge::ms_get_com_data(&mut Overlay::new(&m), 0x3119, 0);
        assert_ne!(swordplay, 0);
        m.u32(0x0231_0cd8, mem2);
        let mut page = [0u8; 16];
        for (k, id) in [0x3119u16, 0xff, 0x3101, 0xff, 0xff, 0xff, 0xff, 0xff].iter().enumerate() {
            page[2 * k..2 * k + 2].copy_from_slice(&id.to_le_bytes());
        }
        m.put(mem2 + 0x28, &page);
        m.put(swordplay + 0x26, &[100]);
        m.put(TOP + 0x5bc, &[40, 100]);
        // its right page empty (all 0xff): Right on the main page would click 3
        m.put(mem2 + 0x38, &[0xff, 0].repeat(8));
        let before = m.0.borrow().clone();
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(*m.0.borrow(), before, "the check wrote into the game");
        let tidus = v.battlers.iter().find(|x| x.index == 0).expect("actor 0");
        assert_eq!((tidus.limit, tidus.limit_max, tidus.left), (40, 100, 1), "only the trigger");
        m.put(TOP + 0x5bc, &[100]);
        let v = read(&m, 1, &mut Overkills::default());
        let tidus = v.battlers.iter().find(|x| x.index == 0).expect("actor 0");
        assert_eq!(tidus.left, 3, "the trigger and the overdrive");
        let b = encode(&v);
        let at = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 0).unwrap();
        assert_eq!(&b[at + 52..at + 56], [100, 100, 3, 0]);
        // lane B28: a right page with Escape (then empty rows) opens on Right: bit 2
        let mut right = [0xff, 0].repeat(8);
        right[..2].copy_from_slice(&0x3003u16.to_le_bytes());
        m.put(mem2 + 0x38, &right);
        let v = read(&m, 2, &mut Overkills::default());
        assert_eq!(v.battlers.iter().find(|x| x.index == 0).expect("actor 0").left, 7, "and the right page");
        // the cell flag: Swordplay in an open list costs gauge
        let w = BTL_LEVELS + BTL_LEVEL;
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.u32(w + 0x20, mem2 + 0x28);
        m.put(w + 0x44, &[3, 0]);
        let v = read(&m, 2, &mut Overkills::default());
        let l = v.list.clone().expect("the specials page");
        assert_eq!(l.cells.iter().map(|c| (c.id, c.overdrive)).collect::<Vec<_>>(), [(0x3119, true), (0xff, false), (0x3101, false)]);
        let b = encode(&v);
        assert_eq!(b[b.len() - 3 * CELL + 3] & 2, 2);
    }

    #[test]
    fn a_gear_cell_carries_its_name_record() {
        // the Weapon list (window 7): 0x5002 (character 1's weapon, name 0x1234), 0x5005 (a free slot), then a command
        let m = battle();
        let equipment = 0x0113_0f2cu32;
        m.put(equipment + 2 * 22, &[0x34, 0x12, 1, 0, 1, 0, 1]);
        m.u32(SAVE_MENU, 8);
        let list = 0x3500_0000u32;
        m.put(list, &[0x02, 0x50, 0x05, 0x50, 0x01, 0x30]);
        let w = BTL_LEVELS + BTL_LEVEL;
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.u32(w + 0x20, list);
        m.put(w + 6, &[7, 0]);
        m.put(w + 0x44, &[3, 0]);
        let before = m.0.borrow().clone();
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(*m.0.borrow(), before, "the read wrote into the game");
        let l = v.list.clone().expect("the weapon list");
        assert_eq!(l.window, 7);
        let gear: Vec<_> = l.cells.iter().map(|c| (c.id, c.gear)).collect();
        assert_eq!(gear, [(0x5002, 0x1234 | 1 << 16 | 1 << 24 | 1 << 31), (0x5005, 0), (0x3001, 0)]);
        let b = encode(&v);
        assert_eq!(b[66], 12, "a cell is 12 bytes");
        // lane B80: the cursor (0) is on a piece, so the gear comparison follows the cells
        assert_eq!(b[68], 1);
        let first = b.len() - COMPARE - 3 * CELL;
        assert_eq!(u32::from_le_bytes(b[first + 8..first + 12].try_into().unwrap()), 0x1234 | 1 << 16 | 1 << 24 | 1 << 31);
    }

    /// A 22-byte equipment slot: name, owner, kind (1 armour), worn by,
    /// formula, power, crit, slots, abilities.
    #[allow(clippy::too_many_arguments)]
    fn equip(m: &Fake, slot: u32, name: u16, character: u8, armor: u8, worn: u8, stats: [u8; 4], abilities: [u16; 4]) {
        let mut r = Vec::new();
        r.extend(name.to_le_bytes());
        r.extend([1, 0, character, armor, worn, 0]);
        r.extend(stats);
        r.extend([0, 0]);
        for a in abilities {
            r.extend(a.to_le_bytes());
        }
        assert_eq!(r.len(), 22);
        m.put(0x0113_0f2c + slot * 22, &r);
    }

    /// The Weapon list of party actor 0 open with its cursor on `cursor`.
    fn gear_list(m: &Fake, ids: &[u16], cursor: i16) {
        let list = 0x3500_0000u32;
        let bytes: Vec<u8> = ids.iter().flat_map(|i| i.to_le_bytes()).collect();
        m.put(list, &bytes);
        let w = BTL_LEVELS + BTL_LEVEL;
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.u32(w + 0x20, list);
        m.put(w + 6, &[7, 0]);
        m.put(w + 8, &[0, 0]);
        m.put(w + 0x42, &cursor.to_le_bytes());
        m.put(w + 0x44, &u16::try_from(ids.len()).unwrap().to_le_bytes());
    }

    #[test]
    fn the_gear_lists_compare_the_piece_under_the_cursor_with_the_one_worn() {
        let m = battle();
        // actor 0 wears weapon slot 3 and armour slot 9 (ply_save +0x2d, +0x2e)
        m.put(PLY_SAVE + 0x2d, &[3, 9]);
        equip(&m, 3, 0x0011, 0, 0, 0, [1, 16, 3, 2], [0x8001, 0x8002, 0x00ff, 0x00ff]);
        equip(&m, 5, 0x0022, 0, 0, 0xff, [0x0b, 20, 6, 4], [0x8002, 0x8007, 0x8009, 0x00ff]);
        equip(&m, 9, 0x0033, 0, 1, 0, [0, 0, 1, 1], [0x8010, 0x00ff, 0x00ff, 0x00ff]);
        equip(&m, 10, 0x0044, 0, 1, 0xff, [0, 0, 0, 2], [0x00ff; 4]);
        // the Weapon list: the worn one, the other, an empty cell; cursor on the other
        gear_list(&m, &[0x5003, 0x5005, 0xff], 1);
        let before = m.0.borrow().clone();
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(*m.0.borrow(), before, "the read wrote into the game");
        let c = v.list.as_ref().and_then(|l| l.compare).expect("a comparison while the weapon list is open");
        let (sel, worn) = (c.selected.unwrap(), c.worn.unwrap());
        assert_eq!(c.armor, 0);
        assert_eq!((sel.id, sel.formula, sel.power, sel.crit, sel.slots), (0x5005, 0x0b, 20, 6, 4));
        assert_eq!(sel.abilities, [0x8002, 0x8007, 0x8009, 0x00ff]);
        assert_eq!(sel.name & 0xffff, 0x0022);
        assert_eq!((worn.id, worn.power, worn.abilities[0]), (0x5003, 16, 0x8001));
        assert!(!c.on_worn());
        let b = encode(&v);
        assert_eq!((u16::from_le_bytes([b[4], b[5]]), u16::from_le_bytes([b[6], b[7]])), (VERSION, HEADER as u16));
        assert_eq!(&b[68..72], &[1, COMPARE as u8, PIECE as u8, 0]);
        let block = &b[b.len() - COMPARE..];
        assert_eq!(&block[..2], &[0, 3], "a weapon; both pieces present, not the worn one");
        let p = &block[4..4 + PIECE];
        assert_eq!(u16::from_le_bytes([p[0], p[1]]), 0x5005);
        assert_eq!((p[2], p[3], p[8], p[9], p[10]), (0, 0x0b, 20, 6, 4));
        assert_eq!(u16::from_le_bytes([p[16], p[17]]), 0x8009);
        // the cursor on the worn piece itself
        gear_list(&m, &[0x5003, 0x5005, 0xff], 0);
        let c = read(&m, 1, &mut Overkills::default()).list.and_then(|l| l.compare).unwrap();
        assert!(c.on_worn());
        assert_eq!(encode(&read(&m, 1, &mut Overkills::default())).iter().rev().nth(COMPARE - 2), Some(&7));
        // on a blank cell (0xff, not gear): no comparison at all, the pane hides
        gear_list(&m, &[0x5003, 0x5005, 0xff], 2);
        let v = read(&m, 2, &mut Overkills::default());
        assert_eq!(v.list.as_ref().unwrap().compare, None, "the cursor on a cell that isn't gear");
        assert_eq!(encode(&v)[68], 0);
        // a free slot in the list (0x5006 never filled) under the cursor: the worn weapon only
        gear_list(&m, &[0x5003, 0x5006], 1);
        let c = read(&m, 3, &mut Overkills::default()).list.and_then(|l| l.compare).unwrap();
        assert_eq!((c.armor, c.selected, c.worn.map(|p| p.id)), (0, None, Some(0x5003)));
        // the Armor list: the worn armour (slot 9) against slot 10
        gear_list(&m, &[0x5009, 0x500a], 1);
        let c = read(&m, 4, &mut Overkills::default()).list.and_then(|l| l.compare).unwrap();
        assert_eq!((c.armor, c.selected.unwrap().id, c.worn.unwrap().id), (1, 0x500a, 0x5009));
        assert_eq!(c.worn.unwrap().abilities, [0x8010, 0xff, 0xff, 0xff]);
        // nothing worn of that kind (0xff): no worn piece
        m.put(PLY_SAVE + 0x2e, &[0xff]);
        let c = read(&m, 5, &mut Overkills::default()).list.and_then(|l| l.compare).unwrap();
        assert_eq!(c.worn, None);
        // another list (a command list) has none
        gear_list(&m, &[0x3001, 0x3002], 0);
        assert_eq!(read(&m, 6, &mut Overkills::default()).list.unwrap().compare, None);
    }

    #[test]
    fn a_battler_carries_its_models_head_point() {
        let m = battle();
        // the fiend's field character: point 1 set (w 1), its feet below it (y down)
        let chara = 0x3600_0000u32;
        m.u32(TOP + 20 * SIZE, chara);
        let mut p = Vec::new();
        for v in [1.5f32, -80.0, 40.0, 1.0] {
            p.extend(v.to_le_bytes());
        }
        m.put(chara + CHR_OPTPOS + 16, &p);
        m.put(chara + CHR_OPTPOS_BOTTOM + 4, &(-30.0f32).to_le_bytes());
        // the other fiend's model has no point 1 (w 0): position 0 is not taken for it
        let other = 0x3700_0000u32;
        m.u32(TOP + 21 * SIZE, other);
        m.put(other + CHR_OPTPOS, &p);
        let v = read(&m, 0, &mut Overkills::default());
        let at = |i: u8| v.battlers.iter().position(|x| x.index == i).unwrap();
        assert_eq!(v.battlers[at(20)].head, Some(Head::at([1.5, -80.0, 40.0], -30.0)));
        assert_eq!(v.battlers[at(21)].head, None, "no point 1");
        assert_eq!(v.battlers[at(0)].head, None, "no model");
        let b = encode(&v);
        let r = &b[HEADER + BATTLER * at(20)..][..BATTLER];
        assert_eq!(r[55], 1);
        let f = |o: usize| f32::from_le_bytes(r[o..o + 4].try_into().unwrap());
        assert_eq!((f(56), f(60), f(64), f(68)), (1.5, -80.0, 40.0, -30.0));
        assert_eq!(b[HEADER + BATTLER * at(21) + 55], 0);
        // a point the game has not computed (NaN) is not handed on
        m.put(chara + CHR_OPTPOS + 20, &f32::NAN.to_le_bytes());
        assert_eq!(read(&m, 1, &mut Overkills::default()).battlers[at(20)].head, None);
    }

    #[test]
    fn party_swap_status_and_reserve_members_follow_the_games_rules() {
        let m = battle();
        kernel_table(&m, 0x0112_a92c, 0x2100_0000); // command table
        kernel_table(&m, 0x0112_a940, 0x2200_0000); // item/command table
        kernel_table(&m, 0x0112_a938, 0x2300_0000); // ply_rom table (KERNEL_PLY_ROM for MsGetSaveChrSummon)
        // Configure command 0x3002 (Change) as item-like window 0xa (+0x16 = 0x10, +0x17 = 0xa)
        let cmd_change = ffx_battle::stat::bridge::ms_get_com_data(&mut Overlay::new(&m), 0x3002, 0);
        assert_ne!(cmd_change, 0);
        m.put(cmd_change + 0x16, &[0x10, 0x0a]);
        // Open top-level command list for actor 0
        m.put(BTL_ACTION_DEPTH, &[0]);
        m.put(BTL_LEVELS + 8, &0u16.to_le_bytes());
        // With no reserve members (+0x10 = 0 on actors 2..7), swap reports SWAP_NO_RESERVE
        let v = read(&m, 1, &mut Overkills::default());
        assert_eq!(v.swap_status, SWAP_NO_RESERVE);
        assert!(v.reserve.is_empty());
        assert_eq!(encode(&v)[51], 0x80 | SWAP_NO_RESERVE);
        assert_eq!(encode(&v)[71], 0);

        // Add reserve member 3 (Kimahri): joined (+0x10=1), not on field (+0xdc8=0, +0xdcd=0), HP 644/844, MP 78/118, OD 50/100
        let k = TOP + 3 * SIZE;
        m.put(k + 0x10, &[1]);
        m.u32(k + 0x5d0, 644);
        m.u32(k + 0x594, 844);
        m.u32(k + 0x5d4, 78);
        m.u32(k + 0x598, 118);
        m.put(k + 0x5bc, &[50, 100]);
        m.put(k + 0x613, &[2]); // hasted
        // Put Kimahri in PARTY_EXTRA[0]
        m.put(0x0112_c8a3, &[3, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff]);
        let before = m.0.borrow().clone();
        let v = read(&m, 2, &mut Overkills::default());
        assert_eq!(*m.0.borrow(), before, "read must not mutate game memory");
        assert_eq!(v.swap_status, SWAP_ALLOWED);
        assert_eq!(v.reserve.len(), 1);
        let r = &v.reserve[0];
        assert_eq!((r.index, r.flags, r.limit, r.limit_max), (3, 4, 50, 100));
        assert_eq!((r.hp, r.max_hp, r.mp, r.max_mp), (644, 844, 78, 118));
        assert_eq!((r.weapon_model, r.armour_model), (0, 0), "no gear worn: no models");
        let wire = encode(&v);
        assert_eq!(u16::from_le_bytes([wire[4], wire[5]]), VERSION);
        assert_eq!(wire[51], 0x80 | SWAP_ALLOWED);
        assert_eq!(wire[71], 1);
        let tail = wire.len() - 24;
        assert_eq!(&wire[tail..tail + 4], &[3, 4, 50, 100]);
        assert_eq!(i32::from_le_bytes(wire[tail + 8..tail + 12].try_into().unwrap()), 644);
        assert_eq!(i32::from_le_bytes(wire[tail + 12..tail + 16].try_into().unwrap()), 844);
        assert_eq!(i32::from_le_bytes(wire[tail + 16..tail + 20].try_into().unwrap()), 78);
        assert_eq!(i32::from_le_bytes(wire[tail + 20..tail + 24].try_into().unwrap()), 118);

        // When target lists (B92) AND reserve members (B85) are both present in v6, reserve sits AFTER target masks.
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.put(BTL_LEVELS + BTL_LEVEL + 2, &[1]);
        m.put(TARGET_PARTY_COUNT, &1u16.to_le_bytes());
        m.u32(TARGET_PARTY_LIST, 1 << 0);
        m.put(TARGET_MONSTER_COUNT, &1u16.to_le_bytes());
        m.u32(TARGET_MONSTER_LIST, 1 << 20);
        let both = encode(&read(&m, 5, &mut Overkills::default()));
        assert_eq!((both[71], both[72], both[73]), (1, 1, 1));
        let r_at = both.len() - 24;
        let t_at = r_at - 8;
        assert_eq!(u32::from_le_bytes(both[t_at..t_at + 4].try_into().unwrap()), 1 << 0);
        assert_eq!(u32::from_le_bytes(both[t_at + 4..t_at + 8].try_into().unwrap()), 1 << 20);
        assert_eq!(&both[r_at..r_at + 4], &[3, 4, 50, 100]);
        m.put(BTL_ACTION_DEPTH, &[0]);

        // Battle forbids Change (actor 0 bit 2 of +0x690 -> MsGetCommandUse(0, 0x3002) == 1)
        m.put(TOP + 0x690, &(1u16 << 2).to_le_bytes());
        assert_eq!(read(&m, 3, &mut Overkills::default()).swap_status, SWAP_FORBIDDEN);
        m.put(TOP + 0x690, &[0, 0]);

        // Aeon active: actor 8 has ply_rom +0x10 bit 2 set
        let ply8 = ffx_kernel::bridge::ms_get_excel_data(&mut Overlay::new(&m), 8, 0x2300_0000, 0);
        m.put(ply8 + 0x10, &[4]);
        m.put(BTL_LEVELS + 8, &8u16.to_le_bytes());
        assert_eq!(read(&m, 4, &mut Overkills::default()).swap_status, SWAP_AEON_ACTIVE);
    }

    /// Lane B284: a member who starts the battle in reserve has no gear actors, so the view reads the gear the
    /// member wears from the save (`ply_save` slots → `MsGetSaveWeapon` records' model at `+0xc`), as the party
    /// picker does, and hands it out apart from the "FXBV" bytes.
    #[test]
    fn reserve_members_carry_their_equipped_gear_models() {
        let m = battle();
        let eq = ffx_battle::save::bridge::EQUIPMENT.ptr(&Overlay::new(&m)).addr;
        // Kimahri (3) in reserve wearing record 12 (weapon w030) and record 13 (armour w0a1)
        let k = TOP + 3 * SIZE;
        m.put(k + 0x10, &[1]);
        m.put(0x0112_c8a3, &[3, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff]);
        let ply = 0x0113_205c + 3 * 0x94;
        m.put(ply + 0x2d, &[12, 13]);
        m.put(eq + 12 * 22 + 2, &[1]);
        m.put(eq + 12 * 22 + 0xc, &0x401eu16.to_le_bytes());
        m.put(eq + 13 * 22 + 2, &[1]);
        m.put(eq + 13 * 22 + 0xc, &0x40a1u16.to_le_bytes());
        // Lulu (5) in reserve with a weapon in a free record (+2 = 0) and no armour (0xff): no models
        let l = TOP + 5 * SIZE;
        m.put(l + 0x10, &[1]);
        m.put(0x0113_205c + 5 * 0x94 + 0x2d, &[14, 0xff]);
        m.put(eq + 14 * 22 + 0xc, &0x4050u16.to_le_bytes());
        let before = m.0.borrow().clone();
        let v = read(&m, 7, &mut Overkills::default());
        assert_eq!(*m.0.borrow(), before, "read must not mutate game memory");
        let gear: Vec<_> = v.reserve.iter().map(|r| (r.index, r.weapon_model, r.armour_model)).collect();
        assert_eq!(gear, vec![(3, 0x401e, 0x40a1), (5, 0, 0)]);
        // the "FXBV" bytes are unchanged by the gear (24-byte records, no statuses)
        let wire = encode(&v);
        assert_eq!(wire[71], 2);
        let mut out = [0xffffu16; 2 * RESERVE_GEAR_CHARACTERS];
        assert_eq!(reserve_gear_into(&v, &mut out), 2);
        assert_eq!(&out[6..8], &[0x401e, 0x40a1]);
        assert_eq!(&out[10..12], &[0, 0]);
        assert!(out[..6].iter().all(|&x| x == 0), "members not in reserve are cleared");
        assert_eq!(reserve_gear_into(&View::default(), &mut out), 0);
        assert!(out.iter().all(|&x| x == 0), "nothing outside a battle");
    }

    #[test]
    fn pending_spoil_models_are_read_and_encoded() {
        use ffx_battle::reward::bridge::{GEAR_RECORD, GEAR_RECORDS, SPOILS};
        let m = battle();
        m.put(SPOILS + 0xd2, &[2]);
        // slot 0: in use, Brotherhood (w001 = 0x4001)
        m.put(SPOILS + GEAR_RECORDS + 2, &[1]);
        m.put(SPOILS + GEAR_RECORDS + 0xc, &0x4001u16.to_le_bytes());
        // slot 1: in use, Buckler (w066 = 0x4042)
        m.put(SPOILS + GEAR_RECORDS + GEAR_RECORD + 2, &[1]);
        m.put(SPOILS + GEAR_RECORDS + GEAR_RECORD + 0xc, &0x4042u16.to_le_bytes());
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(v.spoil_models, vec![0x4001, 0x4042]);
        // the battle view's bytes stay as they were (byte 71 spare, nothing after the cells)
        let b = encode(&v);
        assert_eq!(b[71], 0);
        assert_eq!(b, encode(&View { spoil_models: Vec::new(), ..v.clone() }));
        let mut out = [0u16; MAX_SPOIL_MODELS];
        assert_eq!(spoil_models_into(&v, &mut out), 2);
        assert_eq!(&out[..2], &[0x4001, 0x4042]);
    }

    #[test]
    fn spoil_models_skip_free_records_and_zero_models_and_cap_at_eight() {
        use ffx_battle::reward::bridge::{GEAR_RECORD, GEAR_RECORDS, SPOILS};
        let m = battle();
        // a count past the game's eight records is clamped
        m.put(SPOILS + 0xd2, &[10]);
        for i in 0..10u32 {
            let at = SPOILS + GEAR_RECORDS + i * GEAR_RECORD;
            // record 1 is free, record 2 has no model; the rest are 0x4001 + i
            m.put(at + 2, &[u8::from(i != 1)]);
            let model = if i == 2 { 0 } else { 0x4001 + u16::try_from(i).unwrap() };
            m.put(at + 0xc, &model.to_le_bytes());
        }
        let v = read(&m, 0, &mut Overkills::default());
        assert_eq!(v.spoil_models, vec![0x4001, 0x4004, 0x4005, 0x4006, 0x4007, 0x4008]);
        // a negative count (the game's i8) is none
        m.put(SPOILS + 0xd2, &[0xff]);
        assert!(read(&m, 0, &mut Overkills::default()).spoil_models.is_empty());
        let many = View { spoil_models: (0..12).map(|i| 0x4001 + i).collect(), ..View::default() };
        let mut out = [0xffffu16; MAX_SPOIL_MODELS];
        assert_eq!(spoil_models_into(&many, &mut out), MAX_SPOIL_MODELS);
        assert_eq!(out, [0x4001, 0x4002, 0x4003, 0x4004, 0x4005, 0x4006, 0x4007, 0x4008]);
        assert_eq!(spoil_models_into(&View::default(), &mut out), 0, "nothing outside a battle");
    }

    #[test]
    fn win_battle_refused_outside_dev_build() {
        let m = Fake::default();
        m.put(0x0112_a8e0, &[1]); // active battle
        let mut mem = Overlay::new(&m);
        let err = win_battle(&mut mem, false).expect_err("release build refused");
        assert!(err.contains("development builds only"), "{err}");
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 0, "END_FORCED untouched");
        assert_eq!(mem.read::<u8>(0x0112_a8e0), 1, "STATUS untouched");
        assert!(check_win_battle_allowed(false).is_err());
        assert!(check_win_battle_allowed(true).is_ok());
    }

    #[test]
    fn win_battle_sets_end_forced_and_advances_status_only_when_active() {
        let m = Fake::default();
        assert!(win_battle(&mut Overlay::new(&m), true).is_err(), "not in battle");
        m.put(0x0112_a8e0, &[2]);
        assert!(win_battle(&mut Overlay::new(&m), true).is_err(), "already ending");
        m.put(0x0112_a8e0, &[1]);
        let mut mem = Overlay::new(&m);
        let msg = win_battle(&mut mem, true).expect("active battle");
        assert!(msg.contains("END_FORCED=2"), "{msg}");
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 2);
        assert_eq!(mem.read::<u8>(0x0112_a8e0), 2);
    }

    #[test]
    fn lose_battle_sets_party_fell_only_when_active_and_only_in_dev() {
        let m = Fake::default();
        m.put(0x0112_a8e0, &[1]);
        let mut mem = Overlay::new(&m);
        let err = lose_battle(&mut mem, false).expect_err("release build refused");
        assert!(err.contains("development builds only"), "{err}");
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 0, "END_FORCED untouched");
        assert!(!selftest_wipe_running(["--selftest-sky"]));
        assert!(selftest_wipe_running(["--selftest-wipe"]));
        assert!(selftest_wipe_running(["--selftest-wipe=1"]));
        assert!(lose_battle(&mut Overlay::new(&Fake::default()), true).is_err(), "not in battle");
        m.put(0x0112_a8e0, &[2]);
        assert!(lose_battle(&mut Overlay::new(&m), true).is_err(), "already ending");
        m.put(0x0112_a8e0, &[1]);
        m.put(0x0112_a8e4, &[1]);
        let mut mem = Overlay::new(&m);
        let msg = lose_battle(&mut mem, true).expect("active battle");
        assert!(msg.contains("END_FORCED=1"), "{msg}");
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 1);
        assert_eq!(mem.read::<u8>(0x0112_a8e0), 2);
        assert_eq!(mem.read::<u8>(0x0112_a8e4), 0, "a script camera would hold the end");
    }

    #[test]
    fn lose_battle_waits_while_busy_and_lands_once_per_battle() {
        let m = Fake::default();
        m.put(0x0112_a8e0, &[1]);
        for (addr, what) in [(0x0112_bde1u32, "a queued command"), (0x0112_c9d5, "damage numbers")] {
            m.put(addr, &[1]);
            let mut mem = Overlay::new(&m);
            let err = lose_battle(&mut mem, true).expect_err(what);
            assert!(err.contains("busy"), "{what}: {err}");
            assert_eq!(mem.read::<u8>(0x0112_a8e0), 1, "{what}: step 1 runs on, so the queue drains");
            assert_eq!(mem.read::<u8>(0x0112_c9f1), 0);
            m.put(addr, &[0]);
        }
        // Asked again every 20 frames: once the wipe landed the later asks change nothing, not even where the
        // game's own end puts STATUS back to 1 (a summoner's dismissal, battle_end step 2).
        lose_battle(&mut Overlay::new(&m), true).expect("a quiet active battle");
        // What the wipe wrote is the game's memory now (an overlay's writes stay in the overlay).
        m.put(0x0112_c9f1, &[1]);
        m.put(0x0112_a8e0, &[1]);
        m.put(0x0112_a8e4, &[3]);
        let mut mem = Overlay::new(&m);
        let err = lose_battle(&mut mem, true).expect_err("already forced");
        assert!(err.contains("already forced"), "{err}");
        assert_eq!(mem.read::<u8>(0x0112_a8e0), 1, "the game's own dismissal is left to run");
        assert_eq!(mem.read::<u8>(0x0112_a8e4), 3, "and its camera is left alone");
        m.put(0x0112_c9f1, &[0]);
        m.put(0x0112_c9f4, &[1]);
        assert!(lose_battle(&mut Overlay::new(&m), true).is_err(), "a game over is already under way");
    }

    #[test]
    fn leave_battle_ends_as_an_escape_only_when_active() {
        let m = Fake::default();
        assert!(leave_battle(&mut Overlay::new(&m)).is_err(), "not in battle");
        m.put(0x0112_a8e0, &[2]);
        let mut mem = Overlay::new(&m);
        assert!(leave_battle(&mut mem).unwrap().contains("already ending"));
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 0, "an ending battle keeps its own end");
        m.put(0x0112_a8e0, &[1]);
        m.put(0x0112_a8e4, &[1]); // a tutorial's script camera
        let mut mem = Overlay::new(&m);
        assert!(leave_battle(&mut mem).unwrap().contains("END_FORCED=3"));
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 3);
        assert_eq!(mem.read::<u8>(0x0112_a8e0), 2);
        assert_eq!(mem.read::<u8>(0x0112_a8e4), 0, "the script camera would hold every end step");
        m.put(0x0112_a8e0, &[2]);
        let mut mem = Overlay::new(&m);
        assert!(leave_battle(&mut mem).unwrap().contains("script camera released"), "set again while ending");
        assert_eq!(mem.read::<u8>(0x0112_a8e4), 0);
        m.put(0x0112_a8e4, &[0]);
        m.put(0x0112_a8e0, &[1]);
        m.put(0x0112_c9f1, &[0]);
        for (addr, what) in [(0x0112_bde1u32, "a queued command"), (0x0112_c9d5, "damage numbers")] {
            m.put(addr, &[1]);
            let mut mem = Overlay::new(&m);
            assert!(leave_battle(&mut mem).unwrap().contains("busy"), "{what}");
            assert_eq!(mem.read::<u8>(0x0112_a8e0), 1, "{what}: step 1 runs on, so the queue drains");
            assert_eq!(mem.read::<u8>(0x0112_c9f1), 0);
            m.put(addr, &[0]);
        }
        for ending in [0x17u8, 0x21] {
            m.put(0x0112_a8e0, &[ending]);
            assert!(leave_battle(&mut Overlay::new(&m)).unwrap().contains("already ending"));
        }
        for opening in [3u8, 0x16, 0x22] {
            m.put(0x0112_a8e0, &[opening]);
            let mut mem = Overlay::new(&m);
            assert!(leave_battle(&mut mem).unwrap().contains("not started yet"), "status {opening}");
            assert_eq!(mem.read::<u8>(0x0112_c9f1), 0, "an opening battle is not touched");
            assert_eq!(mem.read::<u8>(0x0112_a8e0), opening);
        }
        // Game over is refused (END_GAME_OVER=1 or END_FORCED=1)
        m.put(0x0112_a8e0, &[0x1e]);
        m.put(0x0112_c9f4, &[1]);
        assert!(leave_battle(&mut Overlay::new(&m)).is_err(), "game over refused");
        m.put(0x0112_c9f4, &[0]);
        m.put(0x0112_c9f1, &[1]);
        assert!(leave_battle(&mut Overlay::new(&m)).is_err(), "END_FORCED=1 game over refused");
        // Magus Sisters / queued-command deadlock at STATUS=2 with END_FORCED=3: bounce back to 1
        m.put(0x0112_a8e0, &[2]);
        m.put(0x0112_c9f1, &[3]);
        m.put(0x0112_bde1, &[1]);
        let mut mem = Overlay::new(&m);
        assert!(leave_battle(&mut mem).unwrap().contains("resuming step 1"));
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 0, "END_FORCED cleared so step 1 drains");
        assert_eq!(mem.read::<u8>(0x0112_a8e0), 1, "STATUS resumed to 1");
    }

    #[test]
    fn a_busy_battle_is_force_ended_only_where_a_soft_reset_could_end_it() {
        // lane B434: the Evrae summon's held command (cue 1) is exactly what the rule does not look at
        let running = ForceEndPlace { status: 1, still: FORCE_END_STILL_UPDATES, ..ForceEndPlace::default() };
        assert_eq!(force_end_rule(running), Ok(()));
        for (what, p) in [
            ("not in a battle", ForceEndPlace { status: 0, ..running }),
            ("still opening", ForceEndPlace { status: 3, ..running }),
            ("already ending", ForceEndPlace { status: 2, ..running }),
            ("ending later", ForceEndPlace { status: 0x1e, ..running }),
            ("game over", ForceEndPlace { game_over: true, ..running }),
            ("a soft reset already asked", ForceEndPlace { end_kind: 6, ..running }),
            ("forced already", ForceEndPlace { end_kind: 5, ..running }),
            ("a file read queued", ForceEndPlace { read_cue: 1, ..running }),
            ("sound effects in transfer", ForceEndPlace { sep_trans: 4, ..running }),
            ("the battle holds soft resets", ForceEndPlace { reset_wait: true, ..running }),
            ("a petrify shatter", ForceEndPlace { stone: 1, ..running }),
            ("an effect motion", ForceEndPlace { effects: 1, ..running }),
            ("a battle still at work", ForceEndPlace { still: FORCE_END_STILL_UPDATES - 1, ..running }),
        ] {
            assert!(force_end_rule(p).is_err(), "{what}");
        }
    }

    #[test]
    fn force_end_sets_end_kind_5_and_nothing_else() {
        let m = Fake::default();
        m.put(0x0112_a8e0, &[1]); // running
        m.put(0x0112_bde1, &[1]); // a command held in the cue, as at Evrae
        let mut mem = Overlay::new(&m);
        assert!(force_end_battle(&mut mem, FORCE_END_STILL_UPDATES - 1).is_err(), "a battle at work is left to end");
        let line = force_end_battle(&mut mem, FORCE_END_STILL_UPDATES).expect("a running battle held still");
        assert!(line.contains("END_KIND 5"), "{line}");
        assert_eq!(mem.read::<u8>(0x0112_a8e3), 5, "END_KIND: ms_battle_process ends the battle this update");
        assert_eq!(mem.read::<u8>(0x0112_a8e0), 1, "STATUS untouched: the end path runs from 1");
        assert_eq!(mem.read::<u8>(0x0112_c9f1), 0, "END_FORCED untouched");
        assert_eq!(mem.read::<u8>(0x0112_bde1), 1, "the cue is the battle's to free");
        let mut again = Overlay::new(&m);
        again.write(0x0112_a8e3u32, 5u8);
        assert!(force_end_battle(&mut again, FORCE_END_STILL_UPDATES).is_err(), "asked once");
        m.put(0x0112_c9f4, &[1]);
        assert!(force_end_battle(&mut Overlay::new(&m), FORCE_END_STILL_UPDATES).is_err(), "game over refused");
    }

    #[test]
    fn not_a_target_is_the_cursor_flag_or_an_empty_monster_slot() {
        // lane B292: the battlers' bit 7
        let m = battle();
        let flags = |m: &Fake, i: u8| {
            let v = read(m, 1, &mut Overkills::default());
            v.battlers.iter().find(|b| b.index == i).map(|b| b.flags)
        };
        assert_eq!(flags(&m, 20).unwrap() & 0x80, 0, "a formation monster is a target");
        assert_eq!(flags(&m, 0).unwrap() & 0x80, 0, "a party member is a target");
        // a prop or holder-bound part: its script clears STAT_CURSOR (property 0x52)
        m.put(TOP + 21 * SIZE + 0xdd9, &[0]);
        assert_eq!(flags(&m, 21).unwrap() & 0x80, 0x80, "cursor flag 0: not a target");
        m.put(TOP + 21 * SIZE + 0xdd9, &[1]);
        // a Sinscale: STAT_EXIST_FLAG and the turn order cleared, STAT_EVENT_CHR clear -> stays a target
        m.put(TOP + 21 * SIZE + 0xdd2, &[0]);
        m.put(TOP + 21 * SIZE + 0xdd7, &[0]);
        let f = flags(&m, 21).unwrap();
        assert_eq!(f & 0x91, 0, "hidden part out of the turn order stays a target");
        // lane B334: an event object (STAT_EVENT_CHR +0xddd != 0) such as Spectral Keeper's glyph circles (m146),
        // Oblitzerator's Crane (m133) or Evrae Altana's Gate Locks (m162/m171) is never a combat target even with
        // STAT_CURSOR set (only Trigger Commands like Move/Open lock/Use crane or tier-1 elementals aim at it).
        m.put(TOP + 21 * SIZE + 0xddd, &[1]);
        m.put(TOP + 21 * SIZE + 0xdde, &0x3103u16.to_le_bytes());
        assert_eq!(flags(&m, 21).unwrap() & 0x80, 0x80, "event object (circle) with STAT_EVENT_CHR=1 is not a target");
        m.put(TOP + 21 * SIZE + 0xdde, &0xffu16.to_le_bytes());
        assert_eq!(flags(&m, 21).unwrap() & 0x80, 0x80, "event object (crane/gate lock) with STAT_EVENT_CHR=1 is not a target");
        m.put(TOP + 21 * SIZE + 0xddd, &[0]);
        assert_eq!(flags(&m, 21).unwrap() & 0x80, 0, "clearing STAT_EVENT_CHR restores target status");
        // party actors are never suppressed by STAT_EVENT_CHR
        m.put(TOP + 0xddd, &[1]);
        assert_eq!(flags(&m, 0).unwrap() & 0x80, 0, "party actor stays a target even with +0xddd=1");
        m.put(TOP + 0xddd, &[0]);
        // a slot the formation leaves empty (ID 0xffff) whose +0xdc8 is left from an earlier battle
        m.put(TOP + 21 * SIZE + 0xe, &0xffffu16.to_le_bytes());
        assert_eq!(flags(&m, 21).unwrap() & 0x80, 0x80, "an empty monster slot is not a target");
        assert!(!not_a_target(0, 1, 0xffff, 1), "a party actor is never an empty monster slot or event object");
    }

    #[test]
    fn target_lists_encode_v5_and_hide_when_battle_is_ending() {
        let m = battle();
        // Clear +0xdd2 (STAT_EXIST_FLAG) on monster 21 (like Sinscales in Echuilles)
        m.put(TOP + 21 * SIZE + 0xdd2, &[0]);
        // Open target pick at depth 1 (kind == 1)
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.put(BTL_LEVELS + BTL_LEVEL + 2, &[1]);
        m.u32(TARGET_MODE, 0);
        m.put(TARGET_PARTY_COUNT, &2u16.to_le_bytes());
        m.u32(TARGET_PARTY_LIST, 1 << 0);
        m.u32(TARGET_PARTY_LIST + 4, 1 << 1);
        m.put(TARGET_MONSTER_COUNT, &2u16.to_le_bytes());
        // Game cursor order puts monster 21 (with +0xdd2 == 0) ahead of monster 20
        m.u32(TARGET_MONSTER_LIST, 1 << 21);
        m.u32(TARGET_MONSTER_LIST + 4, 1 << 20);

        let v = read(&m, 42, &mut Overkills::default());
        assert!(v.in_battle && v.battle_active);
        let t = v.targets.as_ref().expect("target lists read when kind == 1");
        assert_eq!(t.mode, 0);
        assert_eq!(t.party, [1 << 0, 1 << 1]);
        assert_eq!(t.monsters, [1 << 21, 1 << 20]);
        // Monster 21 is still present in v.battlers with bit 0x10 clear
        let m21 = v.battlers.iter().find(|b| b.index == 21).expect("monster 21");
        assert_eq!(m21.flags & 0x10, 0);

        let b = encode(&v);
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]) as usize, HEADER);
        assert_eq!((b[71], b[72], b[73], b[74], b[75]), (0, 2, 2, 0, 3));
        let tail = &b[b.len() - 16..];
        let words: Vec<u32> = tail
            .as_chunks::<4>()
            .0
            .iter()
            .map(|c| u32::from_le_bytes(*c))
            .collect();
        assert_eq!(words, [1 << 0, 1 << 1, 1 << 21, 1 << 20]);

        // Once battle status advances to 2 (ending via win_battle), battle_active is false
        // and neither command list nor target lists are exposed.
        m.put(0x0112_a8e0, &[2]);
        let ending = read(&m, 43, &mut Overkills::default());
        assert!(ending.in_battle && !ending.battle_active);
        assert!(ending.list.is_none() && ending.targets.is_none());
        let eb = encode(&ending);
        assert_eq!((eb[71], eb[72], eb[73], eb[74], eb[75]), (0, 0, 0, 0, 0));
    }

    #[test]
    fn battler_status_mask_and_limit_bar_flag_roundtrip() {
        let m = battle();
        // Party member 0: Protect (+0x60c), Shell (+0x60b), NulBlaze (+0x60f), Auto-Life (+0x616 bit 9), Poison (+0x606 bit 3)
        let p0 = TOP;
        m.put(p0 + 0x606, &((1u16 << 3) | (1u16 << 11)).to_le_bytes()); // poison + threaten bit (without +0x5c6 == 0xff)
        m.put(p0 + 0x60b, &[0xff]); // Shell
        m.put(p0 + 0x60c, &[0xff]); // Protect
        m.put(p0 + 0x60f, &[1]); // NulBlaze
        m.put(p0 + 0x616, &(1u16 << 9).to_le_bytes()); // Auto-Life

        // Monster 20 (a boss aeon): overdrive bar active (+0x718, +0x719, +0x15, +0x40=1.0, limit_max=100) + Doom + Threaten
        let mon = TOP + 20 * SIZE;
        m.put(mon + 0x5bc, &[60, 100]);
        m.put(mon + 0x718, &[1, 1]);
        m.put(mon + 0x15, &[1]);
        m.u32(mon + 0x40, 1.0f32.to_bits());
        m.put(mon + 0x606, &(1u16 << 11).to_le_bytes());
        m.put(mon + 0x5c6, &[0xff]); // active threaten
        m.put(mon + 0x616, &(1u16 << 14).to_le_bytes()); // Doom

        // Monster 21 (ordinary enemy): limit_max > 0 but +0x718 == 0 -> limit_bar must stay clear
        let mon2 = TOP + 21 * SIZE;
        m.put(mon2 + 0x5bc, &[50, 100]);
        m.put(mon2 + 0x718, &[0, 1]);
        m.put(mon2 + 0x15, &[1]);
        m.u32(mon2 + 0x40, 1.0f32.to_bits());

        let v = read(&m, 99, &mut Overkills::default());
        let bp0 = v.battlers.iter().find(|x| x.index == 0).unwrap();
        let want_p0 = (1u64 << 3) | (1u64 << 15) | (1u64 << 16) | (1u64 << 19) | (1u64 << 34);
        assert_eq!(bp0.status_mask, want_p0, "threaten without +0x5c6==0xff must stay clear");
        assert_eq!(bp0.flags & 0x40, 0);

        let b20 = v.battlers.iter().find(|x| x.index == 20).unwrap();
        assert_eq!(b20.flags & 0x40, 0x40, "monster with STAT_LIMIT_BAR_FLAG sets bit 6");
        assert_eq!((b20.limit, b20.limit_max), (60, 100));
        assert_eq!(b20.status_mask, (1u64 << 11) | (1u64 << 39));

        let b21 = v.battlers.iter().find(|x| x.index == 21).unwrap();
        assert_eq!(b21.flags & 0x40, 0, "monster without +0x718 never sets limit_bar");

        // Encoded FXBV carries BATTLER=104 and status_mask at +72..+80
        let wire = encode(&v);
        assert_eq!(wire[40] as usize, BATTLER);
        let at0 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 0).unwrap();
        assert_eq!(u64::from_le_bytes(wire[at0 + 72..at0 + 80].try_into().unwrap()), want_p0);
        let at20 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 20).unwrap();
        assert_eq!(wire[at20 + 1] & 0x40, 0x40);
        assert_eq!(u64::from_le_bytes(wire[at20 + 72..at20 + 80].try_into().unwrap()), (1u64 << 11) | (1u64 << 39));

        // Clearing +0x719 (camera hide), +0x15, +0x40, or killing actor clears bit 6
        for (off, val) in [(0x719u32, vec![0u8]), (0x15, vec![0]), (0x40, 0.0f32.to_le_bytes().to_vec()), (0xdcc, vec![1])] {
            let m2 = battle();
            let a2 = TOP + 20 * SIZE;
            m2.put(a2 + 0x5bc, &[60, 100]);
            m2.put(a2 + 0x718, &[1, 1]);
            m2.put(a2 + 0x15, &[1]);
            m2.u32(a2 + 0x40, 1.0f32.to_bits());
            m2.put(a2 + off, &val);
            let v2 = read(&m2, 100, &mut Overkills::default());
            let x2 = v2.battlers.iter().find(|x| x.index == 20).unwrap();
            assert_eq!(x2.flags & 0x40, 0, "clearing +{off:#x} must hide enemy limit bar");
        }
    }

    #[test]
    fn extra_flags_read_overkill_and_threshold_spent_and_scene() {
        let m = battle();
        // Set battle scene pointers: field = 0x012f, formation = 0x47 -> 0x012f_0047
        let field_ptr = 0x3000_0000u32;
        let group_ptr = 0x3000_0010u32;
        m.u32(0x0112_a9f0, field_ptr);
        m.u32(0x0112_a9fc, group_ptr);
        m.put(field_ptr, &0x012fi16.to_le_bytes());
        m.put(group_ptr, &[0x47u8]);

        // Monster 20: overkill flag (+0xf5f) set, threshold unspent (+0x5a4=500, +0xf60=200)
        let mon20 = TOP + 20 * SIZE;
        m.put(mon20 + 0xf5f, &[1]);
        m.put(mon20 + 0x5a4, &500i32.to_le_bytes());
        m.put(mon20 + 0xf60, &200i32.to_le_bytes());

        // Monster 21: flag clear, threshold spent (+0x5a4=800, +0xf60=0)
        let mon21 = TOP + 21 * SIZE;
        m.put(mon21 + 0x5a4, &800i32.to_le_bytes());
        m.put(mon21 + 0xf60, &0i32.to_le_bytes());

        let v = read(&m, 101, &mut Overkills::default());
        assert_eq!(v.scene, 0x012f_0047);
        let b20 = v.battlers.iter().find(|x| x.index == 20).unwrap();
        let b21 = v.battlers.iter().find(|x| x.index == 21).unwrap();
        let bp0 = v.battlers.iter().find(|x| x.index == 0).unwrap();
        assert_eq!(b20.extra_flags, 1, "overkill flag only");
        assert_eq!(b21.extra_flags, 2, "threshold spent only");
        assert_eq!(bp0.extra_flags, 0, "party member never sets monster overkill flags");

        let wire = encode(&v);
        let at20 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 20).unwrap();
        let at21 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 21).unwrap();
        assert_eq!(wire[at20 + 11], 1);
        assert_eq!(wire[at21 + 11], 2);

        // NO_OVERKILL suppresses threshold-spent bit (bit 1), flag bit 0 still reflects +0xf5f
        m.put(0x0112_a914, &[1]);
        let v2 = read(&m, 102, &mut Overkills::default());
        assert_eq!(v2.battlers.iter().find(|x| x.index == 21).unwrap().extra_flags, 0);
        // Outside battle: scene is 0
        m.put(0x0112_a8e0, &[0]);
        assert_eq!(read(&m, 103, &mut Overkills::default()).scene, 0);
    }

    #[test]
    fn overkill_threshold_left_no_overkill_party_and_sensor_hidden() {
        let m = battle();

        // Party member 0: even if +0x5a4/+0xf60/+0x5b8 hold non-zero data, party actors read 0
        let p0 = TOP;
        m.put(p0 + 0x5a4, &999i32.to_le_bytes());
        m.put(p0 + 0xf60, &444i32.to_le_bytes());
        m.put(p0 + 0x5b8, &[8]);

        // Monster 20: active threshold 500, partial counter 200
        let mon20 = TOP + 20 * SIZE;
        m.put(mon20 + 0x5a4, &500i32.to_le_bytes());
        m.put(mon20 + 0xf60, &200i32.to_le_bytes());

        // Monster 21: threshold 800, overshot counter -150 -> left clamps to 0, bit 1 set; hidden from Sensor (+0x5b8 bit 3)
        let mon21 = TOP + 21 * SIZE;
        m.put(mon21 + 0x5a4, &800i32.to_le_bytes());
        m.put(mon21 + 0xf60, &(-150i32).to_le_bytes());
        m.put(mon21 + 0x5b8, &[8]);

        // Monster 22: non-positive threshold 0, counter 100 -> both read 0
        let mon22 = TOP + 22 * SIZE;
        m.put(mon22 + 0xdc8, &[1]);
        m.put(mon22 + 0xdd9, &[1]);
        m.put(mon22 + 0xe, &0x1002u16.to_le_bytes());
        m.put(mon22 + 0x5a4, &0i32.to_le_bytes());
        m.put(mon22 + 0xf60, &100i32.to_le_bytes());

        let v = read(&m, 200, &mut Overkills::default());
        let bp0 = v.battlers.iter().find(|x| x.index == 0).unwrap();
        let b20 = v.battlers.iter().find(|x| x.index == 20).unwrap();
        let b21 = v.battlers.iter().find(|x| x.index == 21).unwrap();
        let b22 = v.battlers.iter().find(|x| x.index == 22).unwrap();

        assert_eq!((bp0.overkill_threshold, bp0.overkill_left, bp0.extra_flags), (0, 0, 0));
        assert_eq!((b20.overkill_threshold, b20.overkill_left, b20.extra_flags), (500, 200, 0));
        assert_eq!((b21.overkill_threshold, b21.overkill_left, b21.extra_flags), (800, 0, 2 | 4));
        assert_eq!((b22.overkill_threshold, b22.overkill_left, b22.extra_flags), (0, 0, 0));

        // Encoded wire carries BATTLER=104 with threshold at +80..+84 and left at +84..+88
        let wire = encode(&v);
        assert_eq!(wire[40] as usize, 104);
        let at20 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 20).unwrap();
        assert_eq!(i32::from_le_bytes(wire[at20 + 80..at20 + 84].try_into().unwrap()), 500);
        assert_eq!(i32::from_le_bytes(wire[at20 + 84..at20 + 88].try_into().unwrap()), 200);
        let at21 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 21).unwrap();
        assert_eq!(i32::from_le_bytes(wire[at21 + 80..at21 + 84].try_into().unwrap()), 800);
        assert_eq!(i32::from_le_bytes(wire[at21 + 84..at21 + 88].try_into().unwrap()), 0);
        assert_eq!(wire[at21 + 11], 2 | 4);

        // MENU_LOOK (0x0112_a915) overrides the hidden-from-Sensor bit
        m.put(0x0112_a915, &[1]);
        let v_look = read(&m, 201, &mut Overkills::default());
        assert_eq!(v_look.battlers.iter().find(|x| x.index == 21).unwrap().extra_flags & 4, 0);

        // NO_OVERKILL (0x0112_a914) zeroes threshold and left on every monster
        m.put(0x0112_a914, &[1]);
        let v_no_ok = read(&m, 202, &mut Overkills::default());
        for idx in [20u8, 21, 22] {
            let b = v_no_ok.battlers.iter().find(|x| x.index == idx).unwrap();
            assert_eq!((b.overkill_threshold, b.overkill_left), (0, 0), "NO_OVERKILL zeroes actor {idx}");
            assert_eq!(b.extra_flags & 2, 0);
        }
    }

    #[test]
    fn doom_counter_and_status_counters_encode_from_actor_memory() {
        let m = battle();
        let p0 = TOP;
        m.put(p0 + 0x616, &(1u16 << 14).to_le_bytes()); // Doom
        m.put(p0 + 0x5c8, &[5, 5]); // doom_counter=5, doom_counter_init=5
        m.put(p0 + 0x608, &[3, 0, 2, 0xff, 0, 0, 1, 0, 0, 0, 10, 0xff, 0]); // Sleep 3, Dark 2, Shell inf, NulTide 1, Regen 10, Haste inf

        let mon20 = TOP + 20 * SIZE;
        m.put(mon20 + 0x616, &(1u16 << 14).to_le_bytes()); // Doom
        m.put(mon20 + 0x5c8, &[7, 7]); // doom_counter=7, doom_counter_init=7
        m.put(mon20 + 0x609, &[4]); // Silence 4
        m.put(mon20 + 0x614, &[3]); // Slow 3

        let v = read(&m, 300, &mut Overkills::default());
        let bp0 = v.battlers.iter().find(|x| x.index == 0).unwrap();
        let b20 = v.battlers.iter().find(|x| x.index == 20).unwrap();
        assert_eq!((bp0.doom_counter, bp0.doom_counter_init), (5, 5));
        assert_eq!(bp0.status_counters, [3, 0, 2, 0xff, 0, 0, 1, 0, 0, 0, 10, 0xff, 0]);
        assert_eq!((b20.doom_counter, b20.doom_counter_init), (7, 7));
        assert_eq!(b20.status_counters[1], 4);
        assert_eq!(b20.status_counters[12], 3);

        let wire = encode(&v);
        assert_eq!(wire[40] as usize, 104);
        let at0 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 0).unwrap();
        assert_eq!((wire[at0 + 88], wire[at0 + 89]), (5, 5));
        assert_eq!(&wire[at0 + 90..at0 + 103], &[3, 0, 2, 0xff, 0, 0, 1, 0, 0, 0, 10, 0xff, 0]);
        let at20 = HEADER + BATTLER * v.battlers.iter().position(|x| x.index == 20).unwrap();
        assert_eq!((wire[at20 + 88], wire[at20 + 89]), (7, 7));
        assert_eq!(wire[at20 + 91], 4);
        assert_eq!(wire[at20 + 102], 3);

        // Doom ticks down on monster 20 (7 -> 6)
        m.put(mon20 + 0x5c8, &[6]);
        let v2 = read(&m, 301, &mut Overkills::default());
        let b20_2 = v2.battlers.iter().find(|x| x.index == 20).unwrap();
        assert_eq!((b20_2.doom_counter, b20_2.doom_counter_init), (6, 7));
    }

    #[test]
    fn full_summons_flag_sets_save_menu_bit_without_clobbering_other_bits() {
        assert!(!full_summons_check_running(["ffxu", "--bench=summon"]));
        assert!(
            !full_summons_check_running(["ffxu", "--bench-full-summons"]),
            "--bench-full-summons alone without an active --bench self-check run must be refused"
        );
        assert!(full_summons_check_running(["ffxu", "--bench=summon", "--bench-full-summons"]));
        assert!(full_summons_check_running(["ffxu", "--bench", "summon", "--bench-full-summons"]));

        let m = battle();
        m.put(SAVE_MENU, &0x0000_0008u32.to_le_bytes()); // hiragana bit set, aeons short (0x800 clear)
        let mut ov = Overlay::new(&m);
        assert!(enable_full_summons_for_self_check(&mut ov, false).is_err());
        assert_eq!(Mem::read::<u32>(&ov, SAVE_MENU), 0x0000_0008);

        let msg = enable_full_summons_for_self_check(&mut ov, true).unwrap();
        assert!(msg.contains("0x8 -> 0x808"), "{msg}");
        assert_eq!(Mem::read::<u32>(&ov, SAVE_MENU), 0x0000_0808);
    }

    /// Lane B430: monster 20's first hit record.
    fn hit_record() -> u32 {
        TOP + 20 * SIZE + 0x774
    }

    /// Lane B430: a battle whose thief 0 took three potions (`rec` gets the steal).
    fn stole(m: &Fake, rec: u32) {
        m.put(rec + 2, &[0, 0]);
        m.put(rec + 7, &[1]);
        m.put(rec + 8, &[3, 0]);
        m.put(rec + 0xa, &[0x00, 0x20]);
    }

    /// Lane B430: a command's calculation on `m`: what the hook on `MsCalcCommand`
    /// does around the game's own code (`game`).
    fn calc(m: &Fake, game: impl FnOnce(&Fake)) {
        let ov = Overlay::new(m);
        let before = steal_flags(&ov);
        game(m);
        let after = steal_flags(&ov);
        with_pending(|pending| take_flagged(&ov, [after[0] & !before[0], after[1] & !before[1]], pending));
    }

    #[test]
    fn the_host_tables_the_calculation_the_steals_are_taken_at() {
        let mut table = ffx_host::ports::table();
        register_steals(&mut table);
        let Some(&entry) = table.get(MS_CALC_COMMAND) else {
            panic!("no entry at MsCalcCommand {MS_CALC_COMMAND:#x}");
        };
        assert!(matches!(entry.port, ffx_host::table::Port::Chain(_)), "the steal recorder is chained");
    }

    #[test]
    fn a_steal_is_taken_once_where_its_calculation_flags_it() {
        let m = battle();
        let rec = hit_record();
        let steal = [Stolen { actor: 0, item: 0x2000, count: 3, gil: 0 }];
        let mut seen = Overkills::default();
        assert!(read(&m, 0, &mut seen).stolen.is_empty());
        // the game's calculation wrote the steal into the record: the thief 0, a potion, three of them
        calc(&m, |m| stole(m, rec));
        assert_eq!(read(&m, 1, &mut seen).stolen.as_slice(), &steal);
        // the hit frame shows the message and clears the flag before the next update is read:
        // read at the update boundary alone, the steal was never there
        m.put(rec + 7, &[0]);
        assert_eq!(read(&m, 2, &mut seen).stolen.as_slice(), &steal, "one steal counts once");
        // the same thief steals the same thing again once the record was reused (cleared, then flagged)
        m.put(rec + 2, &[0xff]);
        m.put(rec + 8, &[0, 0]);
        m.put(rec + 0xa, &[0, 0]);
        calc(&m, |m| stole(m, rec));
        assert_eq!(read(&m, 3, &mut seen).stolen.as_slice(), &[steal[0], steal[0]], "a second steal of the same item");
    }

    #[test]
    fn a_flag_still_set_from_an_earlier_calculation_is_no_new_steal() {
        let m = battle();
        let rec = hit_record();
        let mut seen = Overkills::default();
        // the next command is calculated while the first steal's flag is still set (its hit frame is to come)
        calc(&m, |m| stole(m, rec));
        calc(&m, |_| {});
        assert_eq!(read(&m, 1, &mut seen).stolen.as_slice().len(), 1, "only the calculation that set the flag counts");
    }

    #[test]
    fn steals_of_two_targets_in_one_calculation_are_both_taken() {
        let m = battle();
        let first = hit_record();
        let second = TOP + 21 * SIZE + 0xa4c;
        let mut seen = Overkills::default();
        // one calculation (a command on both monsters) flags a record of each
        calc(&m, |m| {
            stole(m, first);
            m.put(second + 2, &[3, 0]);
            m.put(second + 7, &[1]);
            m.put(second + 8, &[1, 0]);
            m.put(second + 0xa, &[0x01, 0x20]);
        });
        assert_eq!(
            read(&m, 1, &mut seen).stolen.as_slice(),
            &[
                Stolen { actor: 0, item: 0x2000, count: 3, gil: 0 },
                Stolen { actor: 3, item: 0x2001, count: 1, gil: 0 },
            ],
            "in the order of the actors they were stolen from"
        );
    }

    #[test]
    fn a_steal_in_the_last_update_of_the_battle_shows_on_the_results() {
        const STATUS: u32 = 0x0112_a8e0;
        let m = battle();
        let rec = hit_record();
        let mut seen = Overkills::default();
        read(&m, 0, &mut seen);
        // the steal is calculated and the battle state is gone before the next read (fled at once)
        calc(&m, |m| stole(m, rec));
        m.put(STATUS, &[0]);
        let v = read(&m, 1, &mut seen);
        assert!(!v.in_battle);
        assert_eq!(v.stolen.as_slice(), &[Stolen { actor: 0, item: 0x2000, count: 3, gil: 0 }]);
        let mut out = [0u8; STOLEN_RECORD * MAX_STOLEN];
        assert_eq!(stolen_into(&v, &mut out), 1);
    }

    #[test]
    fn steals_stay_through_the_results_till_the_next_battle() {
        const STATUS: u32 = 0x0112_a8e0;
        const ACTORS: u32 = 0x0113_34d4;
        let m = battle();
        let rec = hit_record();
        let steal = [Stolen { actor: 0, item: 0x2000, count: 3, gil: 0 }];
        // how the battle state is gone (`STATUS` 0, no actors, no CTB) and for how many updates
        for (how, gap) in [(0, 60), (1, 60), (2, 60), (0, NEW_BATTLE_AFTER)] {
            let mut seen = Overkills::default();
            calc(&m, |m| stole(m, rec));
            assert_eq!(read(&m, 0, &mut seen).stolen.as_slice(), &steal, "how {how}: the steal is taken");
            // the game's hit frame showed the message and cleared the flag
            m.put(rec + 7, &[0]);
            match how {
                1 => m.u32(ACTORS, 0),
                2 => m.u32(CTB_BASE, 0),
                _ => m.put(STATUS, &[0]),
            }
            let mut kept = true;
            for update in 1..=gap {
                let v = read(&m, update, &mut seen);
                kept &= !v.in_battle && v.stolen.as_slice() == steal;
            }
            assert!(kept, "how {how}: the results screen keeps the steal while the battle state is gone");
            let v = read(&m, u32::MAX, &mut seen);
            assert!(!v.in_battle, "how {how}");
            let mut out = [0u8; STOLEN_RECORD * MAX_STOLEN];
            assert_eq!(stolen_into(&v, &mut out), 1, "how {how}: the results screen still gets the steal");
            assert_eq!(&out[..8], &[0, 3, 0x00, 0x20, 0, 0, 0, 0], "how {how}");
            // a battle state again: after the results and the field that is the next battle
            m.put(STATUS, &[1]);
            m.u32(ACTORS, TOP);
            m.u32(CTB_BASE, TABLE);
            let v = read(&m, 101, &mut seen);
            assert!(v.in_battle, "how {how}");
            if gap >= NEW_BATTLE_AFTER {
                assert!(v.stolen.is_empty(), "how {how}, gap {gap}: the next battle starts clean");
                assert_eq!(seen, Overkills::default(), "how {how}, gap {gap}");
            } else {
                assert_eq!(v.stolen.as_slice(), &steal, "how {how}, gap {gap}: too short to be a new battle");
            }
            // the record is clear for the next round
            m.put(rec + 7, &[0]);
            m.put(rec + 2, &[0xff]);
            m.put(rec + 8, &[0, 0]);
            m.put(rec + 0xa, &[0, 0]);
        }
    }

    #[test]
    fn a_short_gap_keeps_the_steal() {
        const STATUS: u32 = 0x0112_a8e0;
        let m = battle();
        let rec = hit_record();
        let steal = [Stolen { actor: 0, item: 0x2000, count: 3, gil: 0 }];
        for gap in 1..NEW_BATTLE_AFTER {
            let mut seen = Overkills::default();
            calc(&m, |m| stole(m, rec));
            read(&m, 0, &mut seen);
            // the hit frame cleared the flag and the record was given out again
            m.put(rec + 7, &[0]);
            m.put(rec + 2, &[0xff]);
            m.put(rec + 8, &[0, 0]);
            m.put(rec + 0xa, &[0, 0]);
            // the battle state is gone for `gap` updates (the change between a multipart battle's parts)
            m.put(STATUS, &[0]);
            for update in 1..=gap {
                assert_eq!(read(&m, update, &mut seen).stolen.as_slice(), &steal, "gap {gap}, update {update}");
            }
            m.put(STATUS, &[1]);
            let v = read(&m, 100, &mut seen);
            assert!(v.in_battle);
            assert_eq!(v.stolen.as_slice(), &steal, "gap {gap}: too short to be a new battle");
        }
    }

    /// Lane B430's review: what a command's calculation pays the steal recorder when nothing was
    /// stolen (an Attack, an Item, a missed Steal): two flag scans and no lock. The number is an
    /// upper bound: the tests' memory is a hash map of bytes, far slower to read than the game's.
    #[test]
    fn a_command_without_a_steal_pays_two_flag_scans_and_no_lock() {
        use std::time::Instant;
        let m = battle();
        let rec = hit_record();
        let mut seen = Overkills::default();
        read(&m, 0, &mut seen);
        // one steal, taken; the game's hit frame has cleared its flag
        calc(&m, |m| stole(m, rec));
        m.put(rec + 7, &[0]);
        const COMMANDS: u32 = 20_000;
        let started = Instant::now();
        for _ in 0..COMMANDS {
            calc(&m, |_| {});
        }
        let ns = started.elapsed().as_nanos() as f64 / f64::from(COMMANDS);
        eprintln!(
            "ffxu battle: the steal recorder on a command calculation without a steal: {ns:.0} ns \
             (two flag scans of 31 actors x 2 hit records x 2 flags, on the tests' hash-map memory)"
        );
        assert_eq!(read(&m, 1, &mut seen).stolen.as_slice().len(), 1, "nothing was taken from the commands without a steal");
        assert!(ns < 100_000.0, "the recorder costs {ns} ns per command calculation");
    }

    #[test]
    fn only_steals_that_got_something_are_kept() {
        let m = battle();
        let rec = hit_record();
        m.put(rec + 2, &[1, 0]);
        let mut seen = Overkills::default();
        // missed (0xffff: something to steal) and nothing to steal (0)
        for count in [0xffffu16, 0] {
            calc(&m, |m| {
                m.put(rec + 7, &[1]);
                m.put(rec + 8, &count.to_le_bytes());
                m.put(rec + 0xa, &[0, 0]);
            });
            assert!(read(&m, 1, &mut seen).stolen.is_empty(), "count {count:#x}");
            m.put(rec + 7, &[0]);
        }
        // Mug's gil: nothing to take, missed, then 250 gil by character 1
        for gil in [u32::MAX, 0, 250] {
            let g = gil;
            calc(&m, |m| {
                m.put(rec + 0xc, &[1]);
                m.u32(rec + 0x10, g);
            });
            let v = read(&m, 3, &mut seen);
            if gil == 250 {
                assert_eq!(v.stolen.as_slice(), &[Stolen { actor: 1, item: 0, count: 0, gil: 250 }]);
            } else {
                assert!(v.stolen.is_empty(), "gil {gil:#x}");
            }
            m.put(rec + 0xc, &[0]);
        }
    }

    #[test]
    fn a_99_count_steal_and_a_mug_are_kept_apart() {
        let m = battle();
        let rec = hit_record();
        m.put(rec + 2, &[4, 0]);
        // Steal with Mug: one calculation flags the item and the gil of the same record
        calc(&m, |m| {
            m.put(rec + 7, &[1]);
            m.put(rec + 8, &[99, 0]);
            m.put(rec + 0xa, &[0x01, 0x20]);
            m.put(rec + 0xc, &[1]);
            m.u32(rec + 0x10, 1250);
        });
        let mut seen = Overkills::default();
        assert_eq!(
            read(&m, 1, &mut seen).stolen.as_slice(),
            &[
                Stolen { actor: 4, item: 0x2001, count: 99, gil: 0 },
                Stolen { actor: 4, item: 0, count: 0, gil: 1250 },
            ]
        );
        let mut out = [0u8; STOLEN_RECORD * MAX_STOLEN];
        assert_eq!(stolen_into(&read(&m, 2, &mut seen), &mut out), 2);
        assert_eq!(&out[..16], &[4, 99, 0x01, 0x20, 0, 0, 0, 0, 4, 0, 0, 0, 0xe2, 0x04, 0, 0]);
    }

    #[test]
    fn at_most_32_steals_are_kept() {
        let m = battle();
        let rec = hit_record();
        m.put(rec + 2, &[0, 0]);
        let mut seen = Overkills::default();
        for n in 0..40u8 {
            // the hit frame cleared the last flag; the record counts from 1 (0: nothing to steal)
            calc(&m, |m| {
                m.put(rec + 8, &[n + 1, 0]);
                m.put(rec + 0xa, &[0x02, 0x20]);
                m.put(rec + 7, &[1]);
            });
            read(&m, u32::from(n), &mut seen);
            m.put(rec + 7, &[0]);
        }
        let v = read(&m, 200, &mut seen);
        assert_eq!(v.stolen.as_slice().len(), MAX_STOLEN);
        assert_eq!(
            (v.stolen.as_slice()[0].count, v.stolen.as_slice()[31].count),
            (1, 32),
            "40 steals came, 32 are kept"
        );
        let mut out = [0u8; STOLEN_RECORD * MAX_STOLEN];
        assert_eq!(stolen_into(&v, &mut out), MAX_STOLEN);
    }
}
