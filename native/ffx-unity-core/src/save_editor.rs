// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B416, save-editor-1): save-block reader and typed edit queue for the bundled save editor mod.

//! Save-block editing on the game thread at frame boundaries (`g_SaveData`, written by the next in-game save).
//!
//! Built so later slices (party/aeon attributes, gear, items/key items/primers, blitzball) add variants to
//! [`SaveEdit`] and sections to [`read_section`] without rewriting the queue, gate, or C ABI.
//!
//! Slice 1 covers:
//! - **Party members available (`0..=6`)**: reads `ply_save +0x2c` (`MsGetSavePlyJoin` bit 0, `MsGetSavePlyLeft`
//!   bit 1, `MsGetSavePlyFix` bit 2, `MsGetSavePlyJoined` bit 4), `IN_PARTY` (`0x011307e8`, 3 front slots), and
//!   `OUT_PARTY` (`0x011307eb`, 17 reserve slots), plus a read-only summary of the 10 aeon slots (`8..=17`, where
//!   `ply_save +0x2c` bit 0/4 mark summoned availability and aeons never enter `IN_PARTY`/`OUT_PARTY`). Writes go
//!   through `MsSetSavePlyJoin` (`0x007869b0`), `MsExchangeSaveParty` (`0x00784d00`), left-compaction of `IN_PARTY`
//!   so `TkMenuExchangePlayerPos` never hits an `0xff` hole, and `TkMenuRefreshPartyList` (`0x008aae10`) so the
//!   Triangle menu's party picker (`party_picker.rs`) and Formation (`formation.rs`) read the updated party list.
//! - **Omega Ruins chests, 12-chest minigame, and progress flags**: uses the verified census of `omeg0000.ebp` (map
//!   258) and `omeg0100.ebp` (map 271), where all 15 chest workers read/write 7 bits across `g_SaveData +
//!   0x03be..=0x03bf` (storage 0 `+0x01d2`), setting opened stand motion `0x50021002` on room load when set (matching
//!   `MapMarkers.IsChestOpened`). The 12 minigame chests (`w9..=w20`) are grouped into 4 alcoves (bits `0x08`, `0x10`,
//!   `0x20`, `0x40` of `save+0x03be`) and share an in-room progressive reward counter `v31` (`storage 6 + 0x94`,
//!   `u32`, read-only here because it lives in script RAM rather than `g_SaveData` and resets to 0 on room load).
//!
//! Slice 4 (lane B457, `items.rs`) adds the inventory, the key items and the Al Bhed primers: reads `items`, `key_items`
//! and `primers`; edits `set_item_count`, `set_key_item` and `set_primer`. Every write goes through the game's own
//! routine (`MsSaveItemUse`, `MsImportantSet` / `TkMsImportantSet`, `MsImportantReset`) and nothing else.
//!
//! Slice 2 (lane B484, `stats.rs`) adds the party's and the aeons' attributes: reads `stats:N` and `abilities:N`;
//! edits `set_stat`, `set_ap`, `set_slv`, `set_kills`, `set_overdrive_mode`, `set_overdrive_current` and
//! `set_learned`. Every write is the game's own arithmetic (`MsSetSaveParam`, `MsSaveAddAP`, `MsGetNextAP`,
//! `MsSetSaveCommand`) under the game's own maximums, or is refused.

use ffx_bridge::Mem;
use ffx_script::vm::{block, ctrl};
use serde_json::{Value, json};

use crate::battle::Source;

mod blitz;
mod items;
mod gear;
mod stats;

/// `g_SaveData` base (`MsGetSaveEventAddress`, `0x00785240`).
pub const SAVE_DATA_BASE: u32 = 0x0112_ca90;
/// `g_PlySave` (`g_SaveData + 0x55cc`, 18 records × `0x94` bytes).
pub const PLY_SAVE: u32 = 0x0113_205c;
pub const PLY_SAVE_SIZE: u32 = 0x94;
pub const PLY_FLAGS: u32 = 0x2c;
/// `g_SaveInParty` (`g_SaveData + 0x3d58`, 3 front slots) and `g_SaveOutParty` (`+0x3d5b`, 17 reserve slots).
pub const IN_PARTY: u32 = 0x0113_07e8;
pub const OUT_PARTY: u32 = 0x0113_07eb;
pub const FRONT_SLOTS: usize = 3;
pub const RESERVE_SLOTS: usize = 17;
#[cfg(test)]
const TOTAL_PARTY_SLOTS: u32 = (FRONT_SLOTS + RESERVE_SLOTS) as u32;
/// Number of playable party members (`0` Tidus .. `6` Rikku). Slot `7` is Seymour (guest); `8..=17` are aeons.
pub const PARTY_MEMBERS: u8 = 7;
pub const AEON_FIRST: u8 = 8;
pub const AEON_COUNT: u8 = 10;

/// `ply_save +0x2c` bits.
pub const PLY_FLAG_JOIN: u8 = 0x01;
pub const PLY_FLAG_LEFT: u8 = 0x02;
pub const PLY_FLAG_FIX: u8 = 0x04;
pub const PLY_FLAG_JOINED: u8 = 0x10;

/// Native game functions invoked on the game thread.
pub const MS_EXCHANGE_SAVE_PARTY: u32 = 0x0078_4d00;
pub const MS_SET_SAVE_PLY_JOIN: u32 = 0x0078_69b0;
pub const TK_MENU_REFRESH_PARTY_LIST: u32 = 0x008a_ae10;

/// Gate addresses (shared with `cheats.rs` and `abi/saves.rs`).
pub(crate) const SPHERE_GRID_RUNNING: u32 = 0x01a8_5f70;
pub(crate) const SAVE_MACHINE_STATE: u32 = 0x00ce_72e8;
pub(crate) const SAVE_SCREEN_STATE: u32 = 0x00cc_b994;
pub(crate) const SAVE_SCREEN_IS_SAVE: u32 = 0x00cc_b99c;
/// `GetU32_00c5a084` (`0x008be320`, `TOMenuTryOpen`): nonzero while the field Triangle menu is enabled.
pub const MENU_ENABLED_GLOBAL: u32 = 0x00c5_a084;

/// True when the player was started with `--selftest-save-editor` (whole, or
/// with `=`). Used to allow `ffxu_selfcheck_full_gauge` during the lane B416
/// live Ronso Rage battle verification without widening it to normal play.
#[must_use]
pub fn self_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref().to_str().is_some_and(|a| {
            a == "--selftest-save-editor" || a.starts_with("--selftest-save-editor=")
        })
    })
}
/// Field event control work 0 (`g_AtelCtrlWorks[0]`, `AtelGetHyoukaMenuEnable` `0x0086bae0`).
pub const CTRL_WORKS: u32 = 0x0132_5ba0;

/// Omega Ruins save offsets relative to `g_SaveData`.
pub const OMEGA_FLAGS_OFFSET: u32 = 0x03be; // storage 0 +0x01d2[0]
pub const OMEGA_CHESTS_01_OFFSET: u32 = 0x03bf; // storage 0 +0x01d2[1]
pub const LAST_SAVE_SPHERE_MAP_OFFSET: u32 = 0x0c54; // storage 0 +0x0a68 (u32)
pub const AIRSHIP_DEST_OFFSET: u32 = 0x0c81; // storage 0 +0x0a95 (u8[2])
pub const PRIMER_KNOWN_OFFSET: u32 = 0x3d10; // u32 bitmask of 26 primers

/// `g_SaveSharedCommands` (`0x011307fc` = `g_SaveData + 0x3d6c`, 16 `u16` words; commands `>= 0x3060` in
/// `MsGetSaveCommand` / `MsSetSaveCommand` `0x00785c50`). Kimahri's 12 Ronso Rages (`0x3068..=0x3073`) live across
/// `g_SaveData + 0x3d6d` (bits `0..=7` for `0x3068..=0x306f`) and `g_SaveData + 0x3d6e` (bits `0..=3` for
/// `0x3070..=0x3073`); Kimahri's `g_PlySave[3]` record is untouched.
pub const SHARED_COMMANDS_OFFSET: u32 = 0x3d6c;
pub const KIMAHRI_CHR: u8 = 3;
pub const RONSO_RAGE_FIRST: u16 = 0x3068;
pub const RONSO_RAGE_LAST: u16 = 0x3073;
pub const RONSO_RAGE_COUNT: usize = 12;

/// Starting Ronso Rages (`0x3068`, `0x3069`): locking them is refused so Kimahri always keeps at least one learned
/// Overdrive (`MsSetRamChrAbility` disables Overdrive group `0xe` if zero Rages are learned, and `0x3068` cannot be
/// re-learned via Lancet from any monster).
#[must_use]
pub const fn is_starting_ronso_rage(cmd: u16) -> bool {
    cmd == RONSO_RAGE_FIRST || cmd == RONSO_RAGE_FIRST + 1
}

/// Maps a Ronso Rage command ID (`0x3068..=0x3073`) to its exact `(save_offset, bit_mask)` byte inside `g_SaveData`,
/// matching `MsGetSaveCommand` / `MsSetSaveCommand` (`ffx_battle::save::command_flag`).
#[must_use]
pub const fn ronso_rage_byte_bit(cmd: u16) -> Option<(u32, u8)> {
    if cmd < RONSO_RAGE_FIRST || cmd > RONSO_RAGE_LAST {
        return None;
    }
    let idx = (cmd - 0x3060) as u32;
    let byte_off = SHARED_COMMANDS_OFFSET + (idx / 8);
    let bit_mask = 1u8 << (idx % 8);
    Some((byte_off, bit_mask))
}

/// Bitmask of all 4 minigame chest clusters in `g_SaveData + 0x03be` (bits 3..=6).
pub const OMEGA_MINIGAME_CLUSTER_MASK: u8 = 0x08 | 0x10 | 0x20 | 0x40;
/// `omeg0000.ebp` `v31` (`storage 6`, `type 5` = `i32`/`u32`): in-room count of non-Mimic minigame chests opened.
/// Lives in script block RAM (not `g_SaveData`); exposed read-only so players can see current-visit progress.
pub const OMEGA_MINIGAME_VAR_OFFSET: u32 = 0x0094;

pub const OMEG00_MAP: u16 = 258;
pub const OMEG01_MAP: u16 = 271;
pub const AIRSHIP_NAVMAP_MAP: u16 = 382;

pub const PARTY_NAMES: [&str; 7] = ["Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku"];
pub const AEON_NAMES: [&str; 10] = [
    "Valefor", "Ifrit", "Ixion", "Shiva", "Bahamut", "Anima", "Yojimbo", "Cindy", "Sandy", "Mindy",
];

const NO_GAME_MAPS: [u32; 4] = [
    0,
    crate::map_jump::TITLE_MAP,
    crate::map_jump::OPENING_MAP,
    crate::map_jump::ATTRACT_MAP,
];

pub(crate) fn no_game_map(map: u32) -> bool {
    NO_GAME_MAPS.contains(&map)
}

fn read_u8(src: &impl Source, at: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(at, &mut b).then_some(b[0])
}

fn read_u32(src: &impl Source, at: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    src.read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn ply(chr: u8) -> u32 {
    PLY_SAVE + PLY_SAVE_SIZE * u32::from(chr)
}

/// Resolves the read-only in-room value of `omeg0000.ebp`'s `v31` (`storage 6 + 0x94`) while in `omeg00`.
#[must_use]
pub fn read_omega_minigame_count(src: &impl Source) -> Option<u32> {
    if read_u32(src, crate::map_jump::CURRENT_MAP)? != u32::from(OMEG00_MAP) {
        return None;
    }
    let blk = read_u32(src, CTRL_WORKS + ctrl::BLOCK)?;
    if blk == 0 {
        return None;
    }
    let s6_off = read_u32(src, blk.wrapping_add(block::STORAGE6))?;
    read_u32(src, blk.wrapping_add(s6_off).wrapping_add(OMEGA_MINIGAME_VAR_OFFSET))
}

// ---- Chest & progress-flag census ------------------------------------------------------------------------------

/// One chest (or shared-flag chest cluster) in the save-editor chest census.
///
/// Later slices can register chests for any area using this same descriptor (`room`, `map_id`, `workers`,
/// `save_offset`, `bit_mask`, `takara`, `gives`, `minigame`). Every worker listed here checks
/// `(g_SaveData[save_offset] & bit_mask) != 0` in its `e0` entry on room load and sets stand motion `0x50021002` when
/// opened, matching `MapMarkers.IsChestOpened`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ChestEntry {
    pub id: &'static str,
    pub area: &'static str,
    pub room: &'static str,
    pub map_id: u16,
    pub label: &'static str,
    pub workers: &'static [u16],
    pub save_offset: u32,
    pub bit_mask: u8,
    pub takara: &'static [u16],
    pub gives: &'static str,
    pub cluster_size: u8,
    pub minigame: bool,
}

/// Progressive rewards for the 12-chest Omega Ruins minigame (`omeg0000.ebp` `w9..=w20`, `takara` #152..=#162, #329):
/// decoded directly from `takara`, `item`, `buki_get` (#44..#49), and `a_ability` kernel tables.
pub const OMEGA_MINIGAME_TAKARA: &[u16] = &[152, 153, 154, 155, 156, 157, 158, 159, 160, 161, 162, 329];
pub const OMEGA_MINIGAME_REWARDS: [&str; 12] = [
    "#1: Lv. 4 Key Sphere x1",
    "#2: Auron Armour (Silenceproof, Darkproof)",
    "#3: Wakka Weapon (Magic Counter, Counterattack)",
    "#4: Lv. 3 Key Sphere x2",
    "#5: Kimahri Armour (Stoneproof, Poisonproof)",
    "#6: Friend Sphere x2",
    "#7: Lv. 4 Key Sphere x1",
    "#8: Yuna Armour (Ice/Fire/Lightning Eater)",
    "#9: Lulu Weapon (Half MP Cost)",
    "#10: Rikku Weapon (Double AP, Double Overdrive)",
    "#11: Teleport Sphere x2",
    "#12: Warp Sphere x99",
];
const OMEGA_MINIGAME_GIVES: &str = "12-chest minigame (Lv. 4 Key Sphere .. Warp Sphere x99) or Mimic";

/// All 7 save bits covering every chest worker (15 total) in Omega Ruins (`omeg00` + `omeg01`).
pub const OMEGA_CHESTS: &[ChestEntry] = &[
    ChestEntry {
        id: "omeg00_south",
        area: "omega_ruins",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "South Alcove (2 chests)",
        workers: &[9, 10],
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x08,
        takara: OMEGA_MINIGAME_TAKARA,
        gives: OMEGA_MINIGAME_GIVES,
        cluster_size: 2,
        minigame: true,
    },
    ChestEntry {
        id: "omeg00_west",
        area: "omega_ruins",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "West Alcove (3 chests)",
        workers: &[11, 12, 13],
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x10,
        takara: OMEGA_MINIGAME_TAKARA,
        gives: OMEGA_MINIGAME_GIVES,
        cluster_size: 3,
        minigame: true,
    },
    ChestEntry {
        id: "omeg00_northwest",
        area: "omega_ruins",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "Northwest Alcove (3 chests)",
        workers: &[14, 15, 16],
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x20,
        takara: OMEGA_MINIGAME_TAKARA,
        gives: OMEGA_MINIGAME_GIVES,
        cluster_size: 3,
        minigame: true,
    },
    ChestEntry {
        id: "omeg00_north",
        area: "omega_ruins",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "North Alcove (4 chests)",
        workers: &[17, 18, 19, 20],
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x40,
        takara: OMEGA_MINIGAME_TAKARA,
        gives: OMEGA_MINIGAME_GIVES,
        cluster_size: 4,
        minigame: true,
    },
    ChestEntry {
        id: "omeg00_center",
        area: "omega_ruins",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "Center Platform",
        workers: &[21],
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x80,
        takara: &[330],
        gives: "Teleport Sphere x1",
        cluster_size: 1,
        minigame: false,
    },
    ChestEntry {
        id: "omeg01_lower",
        area: "omega_ruins",
        room: "omeg01",
        map_id: OMEG01_MAP,
        label: "Inner Ruins Lower Path",
        workers: &[10],
        save_offset: OMEGA_CHESTS_01_OFFSET,
        bit_mask: 0x01,
        takara: &[331],
        gives: "Friend Sphere x1",
        cluster_size: 1,
        minigame: false,
    },
    ChestEntry {
        id: "omeg01_upper",
        area: "omega_ruins",
        room: "omeg01",
        map_id: OMEG01_MAP,
        label: "Inner Ruins Upper Platform",
        workers: &[11],
        save_offset: OMEGA_CHESTS_01_OFFSET,
        bit_mask: 0x02,
        takara: &[332],
        gives: "Magic Sphere x1",
        cluster_size: 1,
        minigame: false,
    },
];

/// Looks up a chest entry by its stable id.
#[must_use]
pub fn chest_by_id(id: &str) -> Option<&'static ChestEntry> {
    OMEGA_CHESTS.iter().find(|c| c.id == id)
}

/// One read-only Omega Ruins progress flag in `g_SaveData`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ProgressFlagEntry {
    pub id: &'static str,
    pub room: &'static str,
    pub map_id: u16,
    pub label: &'static str,
    pub save_offset: u32,
    pub bit_mask: u8,
    pub writable: bool,
    pub note: &'static str,
}

/// Other Omega Ruins progress flags named with confidence from `omeg0000.ebp`, `omeg0100.ebp`, and `hiku2100.ebp`.
/// Kept read-only in slice 1: boss/intro flags affect scripted triggers and room exits, airship unlock is owned by
/// `airship-helper`, and Primer XXVI is owned by `primer-helper` / the later items & primers slice.
pub const OMEGA_FLAGS: &[ProgressFlagEntry] = &[
    ProgressFlagEntry {
        id: "omeg00_intro",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "Intro cutscene watched",
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x01,
        writable: false,
        note: "omeg0000 w30: plays entrance cutscene when clear",
    },
    ProgressFlagEntry {
        id: "omeg00_ultima_weapon",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "Ultima Weapon defeated",
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x02,
        writable: false,
        note: "omeg0000 w45: boss trigger disabled when set",
    },
    ProgressFlagEntry {
        id: "omeg01_omega_weapon",
        room: "omeg01",
        map_id: OMEG01_MAP,
        label: "Omega Weapon defeated",
        save_offset: OMEGA_FLAGS_OFFSET,
        bit_mask: 0x04,
        writable: false,
        note: "omeg0100 w14/w20..w29: platform fights and boss disabled when set",
    },
    ProgressFlagEntry {
        id: "omega_airship_unlocked",
        room: "hiku21",
        map_id: AIRSHIP_NAVMAP_MAP,
        label: "Airship destination unlocked",
        save_offset: AIRSHIP_DEST_OFFSET,
        bit_mask: 0x04,
        writable: false,
        note: "hiku2100 v3 bit 2: use Airship Helper to unlock",
    },
    ProgressFlagEntry {
        id: "omeg00_primer_26",
        room: "omeg00",
        map_id: OMEG00_MAP,
        label: "Al Bhed Primer Vol. XXVI",
        save_offset: PRIMER_KNOWN_OFFSET + 3,
        bit_mask: 0x02, // bit 25 of u32 at +0x3d10
        writable: false,
        note: "omeg0000 w29: use Primer Helper or the primers slice",
    },
];

// ---- Safety gate -----------------------------------------------------------------------------------------------

/// Why a save edit cannot run right now, or `None` when it is safe at a frame boundary.
///
/// Refuses: not running, no game loaded (map 0, title, opening, attract), in battle or battle pending, a blitzball
/// event loaded (`bltz*`: match, tutorial or team menu), any Triangle / game menu open or reserved, sphere grid open,
/// save/load/Al Bhed merge in progress or save screen open, room change queued, or a cutscene / scripted lock where
/// the field menu is disabled or player control is held by an event.
#[must_use]
pub fn gate(src: &impl Source) -> Option<&'static str> {
    use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
    let Some(map) = read_u32(src, CURRENT_MAP) else {
        return Some("the game is not running");
    };
    if no_game_map(map) {
        return Some("no game is loaded");
    }
    if crate::save_borrow::borrowed() {
        return Some(crate::save_borrow::NOT_WHILE_BORROWED);
    }
    if read_u8(src, BATTLE).is_some_and(|v| v != 0) || read_u8(src, BATTLE_PENDING).is_some_and(|v| v != 0) {
        return Some("not in battle");
    }
    if read_u8(src, crate::blitz::BLTZ_FLAG).is_some_and(|v| v != 0) {
        return Some("not during a blitzball game");
    }
    let menu_mask = read_u32(src, MENU_ACTIVE_MASK).unwrap_or(0);
    let menu_reserve = read_u32(src, MENU_RESERVE).unwrap_or(u32::MAX);
    if menu_mask != 0 || menu_reserve != u32::MAX {
        return Some("not while a game menu is open");
    }
    if read_u32(src, SPHERE_GRID_RUNNING).is_some_and(|v| v != 0) {
        return Some("not while the sphere grid is open");
    }
    if read_u32(src, SAVE_MACHINE_STATE).is_some_and(|v| matches!(v, 1..=6 | 0xb..=0x11 | 0x15..=0x1b))
        || (read_u32(src, SAVE_SCREEN_STATE).is_some_and(|v| v != 0)
            && read_u32(src, SAVE_SCREEN_IS_SAVE).is_some_and(|v| v == 1))
    {
        return Some("not while the save screen is open or a save is written or loaded");
    }
    if read_u32(src, JUMP_REQUEST).is_some_and(|v| v != 0) {
        return Some("not during a room change");
    }
    let menu_enabled = read_u32(src, MENU_ENABLED_GLOBAL).unwrap_or(0) != 0;
    let ctrl_ok = read_u8(src, CTRL_WORKS).is_some_and(|b0| b0 & 0x03 == 0x03)
        && read_u8(src, CTRL_WORKS + 1).is_some_and(|b1| b1 & 0x10 != 0 && b1 & 0x04 == 0)
        && read_u8(src, CTRL_WORKS + 2).is_some_and(|b2| b2 & 0x20 == 0)
        && read_u8(src, CTRL_WORKS + 3).is_some_and(|b3| b3 & 0x87 == 0);
    if !menu_enabled || !ctrl_ok {
        return Some("not during a cutscene or while the menu is locked");
    }
    None
}

/// Whether a playable game is loaded (`CURRENT_MAP` is mapped and not in `NO_GAME_MAPS`).
#[must_use]
pub fn game_loaded(src: &impl Source) -> bool {
    use crate::map_jump::CURRENT_MAP;
    read_u32(src, CURRENT_MAP).is_some_and(|map| !no_game_map(map))
}

// ---- Read-only state queries -----------------------------------------------------------------------------------

fn read_party_slots_from_source(src: &impl Source) -> Option<([u8; FRONT_SLOTS], [u8; RESERVE_SLOTS])> {
    let mut front = [0xffu8; FRONT_SLOTS];
    let mut reserve = [0xffu8; RESERVE_SLOTS];
    if !src.read(IN_PARTY, &mut front) || !src.read(OUT_PARTY, &mut reserve) {
        return None;
    }
    Some((front, reserve))
}

/// Reads the save block's party section JSON, or `None` when no game is loaded.
#[must_use]
pub fn read_party_json(src: &impl Source) -> Option<Value> {
    if !game_loaded(src) {
        return None;
    }
    let (front_raw, reserve_raw) = read_party_slots_from_source(src)?;
    let mut members = Vec::with_capacity(usize::from(PARTY_MEMBERS));
    for chr in 0..PARTY_MEMBERS {
        let flags = read_u8(src, ply(chr) + PLY_FLAGS)?;
        let (location, slot) = if let Some(pos) = front_raw.iter().position(|&c| c == chr) {
            ("front", Some(pos))
        } else if let Some(pos) = reserve_raw.iter().position(|&c| c == chr) {
            ("reserve", Some(pos + 3))
        } else {
            ("none", None)
        };
        members.push(json!({
            "index": chr,
            "name": PARTY_NAMES[usize::from(chr)],
            "flags": flags,
            "can_join": (flags & PLY_FLAG_JOIN) != 0,
            "left": (flags & PLY_FLAG_LEFT) != 0,
            "fixed": (flags & PLY_FLAG_FIX) != 0,
            "ever_joined": (flags & PLY_FLAG_JOINED) != 0,
            "location": location,
            "slot": slot,
        }));
    }
    let front: Vec<Value> = front_raw
        .iter()
        .map(|&c| if c < PARTY_MEMBERS { json!(c) } else { Value::Null })
        .collect();
    let reserve: Vec<u8> = reserve_raw.iter().copied().filter(|&c| c < PARTY_MEMBERS).collect();
    let mut aeons = Vec::with_capacity(usize::from(AEON_COUNT));
    for i in 0..AEON_COUNT {
        let chr = AEON_FIRST + i;
        let flags = read_u8(src, ply(chr) + PLY_FLAGS)?;
        aeons.push(json!({
            "index": chr,
            "name": AEON_NAMES[usize::from(i)],
            "can_join": (flags & PLY_FLAG_JOIN) != 0,
            "ever_joined": (flags & PLY_FLAG_JOINED) != 0,
        }));
    }
    Some(json!({
        "members": members,
        "front": front,
        "reserve": reserve,
        "aeons": aeons,
    }))
}

/// Reads the save block's Omega Ruins chests, 12-chest minigame metadata, and progress flags JSON, or `None` with no game.
#[must_use]
pub fn read_omega_json(src: &impl Source) -> Option<Value> {
    use crate::map_jump::CURRENT_MAP;
    let map = read_u32(src, CURRENT_MAP)?;
    if no_game_map(map) {
        return None;
    }
    let mut chests = Vec::with_capacity(OMEGA_CHESTS.len());
    for c in OMEGA_CHESTS {
        let byte = read_u8(src, SAVE_DATA_BASE + c.save_offset)?;
        chests.push(json!({
            "id": c.id,
            "area": c.area,
            "room": c.room,
            "map": c.map_id,
            "label": c.label,
            "workers": c.workers,
            "opened": (byte & c.bit_mask) != 0,
            "gives": c.gives,
            "cluster_size": c.cluster_size,
            "minigame": c.minigame,
            "save_offset": c.save_offset,
            "bit_mask": c.bit_mask,
        }));
    }
    let mut flags = Vec::with_capacity(OMEGA_FLAGS.len());
    for f in OMEGA_FLAGS {
        let byte = read_u8(src, SAVE_DATA_BASE + f.save_offset)?;
        flags.push(json!({
            "id": f.id,
            "room": f.room,
            "map": f.map_id,
            "label": f.label,
            "set": (byte & f.bit_mask) != 0,
            "writable": f.writable,
            "save_offset": f.save_offset,
            "bit_mask": f.bit_mask,
            "note": f.note,
        }));
    }
    let last_save_map = read_u32(src, SAVE_DATA_BASE + LAST_SAVE_SPHERE_MAP_OFFSET).unwrap_or(0);
    let minigame_count = read_omega_minigame_count(src);
    let minigame_next_reward = minigame_count
        .and_then(|c| OMEGA_MINIGAME_REWARDS.get(c as usize).copied())
        .unwrap_or("All 12 rewards claimed (reset clusters or re-enter room)");
    Some(json!({
        "current_map": map,
        "in_omeg00": map == u32::from(OMEG00_MAP),
        "in_omeg01": map == u32::from(OMEG01_MAP),
        "chests": chests,
        "flags": flags,
        "last_save_sphere_omega": last_save_map == u32::from(OMEG00_MAP),
        "minigame_count": minigame_count,
        "minigame_next_reward": minigame_count.map(|_| minigame_next_reward),
        "minigame_rewards": OMEGA_MINIGAME_REWARDS,
    }))
}

/// Reads Kimahri's 12 Ronso Rages (`0x3068..=0x3073`) from `g_SaveSharedCommands` (`g_SaveData + 0x3d6d..=0x3d6e`),
/// or `None` when no game is loaded. Command display names are resolved by the host from the game's own command text at
/// run time and are never hardcoded here.
#[must_use]
pub fn read_ronso_json(src: &impl Source) -> Option<Value> {
    if !game_loaded(src) {
        return None;
    }
    let kimahri_flags = read_u8(src, ply(KIMAHRI_CHR) + PLY_FLAGS)?;
    let kimahri_joined = (kimahri_flags & PLY_FLAG_JOIN) != 0;
    let mut rages = Vec::with_capacity(RONSO_RAGE_COUNT);
    let mut unlocked_count = 0u32;
    for cmd in RONSO_RAGE_FIRST..=RONSO_RAGE_LAST {
        let (save_offset, bit_mask) = ronso_rage_byte_bit(cmd)?;
        let byte = read_u8(src, SAVE_DATA_BASE + save_offset)?;
        let unlocked = (byte & bit_mask) != 0;
        if unlocked {
            unlocked_count += 1;
        }
        rages.push(json!({
            "cmd": cmd,
            "unlocked": unlocked,
            "starting": is_starting_ronso_rage(cmd),
            "save_offset": save_offset,
            "bit_mask": bit_mask,
        }));
    }
    Some(json!({
        "kimahri_joined": kimahri_joined,
        "unlocked_count": unlocked_count,
        "total": RONSO_RAGE_COUNT,
        "rages": rages,
    }))
}

/// Reads a named section (`"party"`, `"omega"`, `"ronso"`, `"room_flags"`, slice 2's `"stats:N"` and
/// `"abilities:N"`, slice 4's `"items"`, `"key_items"`, `"primers"`, or slice 5's `"blitzball"`).
/// Returns `Ok(Some(json))` when loaded, `Ok(None)` when no game is loaded, or `Err` for an unknown section.
pub fn read_section(src: &impl Source, section: &str) -> Result<Option<Value>, String> {
    match section {
        "party" => Ok(read_party_json(src)),
        "omega" => Ok(read_omega_json(src)),
        "ronso" => Ok(read_ronso_json(src)),
        "room_flags" => Ok(crate::room_flags::read_json(src)),
        "items" => Ok(items::read_items_json(src)),
        "key_items" => Ok(items::read_key_items_json(src)),
        "primers" => Ok(items::read_primers_json(src)),
        "gear" => Ok(gear::read_gear_json(src)),
        "blitzball" => Ok(blitz::read_blitzball_json(src)),
        s if s.starts_with("stats:") || s.starts_with("abilities:") => stats::read_section(src, s),
        _ => Err(format!("unknown save editor section '{section}'")),
    }
}

// ---- Typed edit queue ------------------------------------------------------------------------------------------

/// A single validated save-block mutation. Later slices add variants here without changing the ABI.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum SaveEdit {
    /// Turn `can_join` (`ply_save +0x2c` bit 0) on or off for character `chr` (`0..=6`).
    SetPartyJoin { chr: u8, can_join: bool },
    /// Move joined character `chr` (`0..=6`) to front slot `0..=2` or reserve (`3`).
    SetPartySlot { chr: u8, slot: u8 },
    /// Set or clear an Omega Ruins chest's opened bit in `g_SaveData`.
    SetChestFlag { id: String, opened: bool },
    /// Clear all 4 Omega Ruins minigame chest cluster bits (`0x08|0x10|0x20|0x40`) in `g_SaveData + 0x03be`.
    ResetOmegaMinigame,
    /// Unlock or lock one of Kimahri's Ronso Rages (`0x3068..=0x3073`) in `g_SaveSharedCommands`.
    SetRonsoRage { cmd: u16, unlocked: bool },
    /// Lane B445 (room-flags): write `value` to a room flag byte (`g_SaveData + save_offset`) that the running room's
    /// script tests before a door, gate or lift effect ([`crate::room_flags`]). `map` is the room the page read; the
    /// edit is refused when the game is in another room or the offset is not one of that room's listed flags.
    /// `reload` re-enters the room by the entrance the player came in by, so the room's scripts place the object anew.
    SetRoomFlag { map: u16, save_offset: u32, value: i32, reload: bool },
    /// Slice 4: set how many of item `item` (`0x2000..=0x206f`) the inventory holds (`0..=99`); `0` removes it.
    SetItemCount { item: u16, count: u8 },
    /// Slice 4: hold (`held`) or no longer hold key item `id` (`0xa000..=0xa07f`). Removing one the story checks
    /// needs `confirm`, so the mod asks for a second press.
    SetKeyItem { id: u16, held: bool, confirm: bool },
    /// Slice 4: know or no longer know Al Bhed primer `n` (`1..=26`): its key item and its letter.
    SetPrimer { n: u8, known: bool },
    /// Slice 2 (B484): set HP, MP, a maximum or one of the eight stats of character `chr` (`0..=17`).
    SetStat { chr: u8, stat: stats::Stat, value: u32 },
    /// Slice 2 (B484): set party member `chr`'s AP (`0..=999,999,999`).
    SetAp { chr: u8, ap: u32 },
    /// Slice 2 (B484): set party member `chr`'s S.Lv (`0..=99`).
    SetSlv { chr: u8, slv: u8 },
    /// Slice 2 (B484): set the kill counter of character `chr` (`0..=99,999,999`).
    SetKills { chr: u8, kills: u32 },
    /// Slice 2 (B484): make party member `chr` learn or forget Overdrive mode `mode` (`0..=16`).
    SetOverdriveMode { chr: u8, mode: u8, learned: bool },
    /// Slice 2 (B484): switch party member `chr`'s Overdrive mode to a learned `mode`.
    SetOverdriveCurrent { chr: u8, mode: u8 },
    /// Slice 2 (B484): make character `chr` learn or forget the ability `cmd` of one of its tabs.
    SetLearned { chr: u8, cmd: u16, learned: bool },
    /// Slice 3 (B499): set ability `index` (`1..=4`) of equipment `slot` (`0..=199`) to `ability` (`0x8000..=0x8fff`),
    /// which must be a valid auto-ability for the piece's type.
    SetGearAbility { slot: u8, index: u8, ability: u16 },
    /// Slice 3 (B499): clear ability `index` (`1..=4`) of equipment `slot` (`0x00ff`).
    ClearGearAbility { slot: u8, index: u8 },
    /// Slice 3 (B499): set the slot count (`1..=4`) of equipment `slot`, never fewer than the abilities present.
    SetGearSlots { slot: u8, slots: u8 },
    /// Slice 5 (B518): set blitzball player `player` (`0..=59`) to `level` (`1..=99`); the tech slot count is set
    /// from the level the game's way (3, 7, 12, 20, 30).
    SetBlitzLevel { player: u8, level: u8 },
    /// Slice 5 (B518): make blitzball player `player` learn or forget tech `tech` (`1..=60`).
    SetBlitzTechLearned { player: u8, tech: u8, learned: bool },
    /// Slice 5 (B518): put tech `tech` (`0` clears, `1..=60`) into equipped slot `slot` (`0..=4`) of `player`.
    SetBlitzEquipped { player: u8, slot: u8, tech: u8 },
}

/// Parses and validates a JSON edit request before queuing it.
pub fn parse_edit(request_json: &str) -> Result<SaveEdit, String> {
    let v: Value = serde_json::from_str(request_json).map_err(|e| format!("invalid save edit JSON: {e}"))?;
    let op = v.get("op").and_then(Value::as_str).ok_or_else(|| "missing 'op' field".to_string())?;
    match op {
        "set_party_join" => {
            let chr = parse_chr(&v)?;
            let can_join = v
                .get("can_join")
                .and_then(Value::as_bool)
                .ok_or_else(|| "set_party_join: 'can_join' must be a boolean".to_string())?;
            Ok(SaveEdit::SetPartyJoin { chr, can_join })
        }
        "set_party_slot" => {
            let chr = parse_chr(&v)?;
            let slot_u64 = v
                .get("slot")
                .and_then(Value::as_u64)
                .ok_or_else(|| "set_party_slot: 'slot' must be 0..=3 (0..=2 front, 3 reserve)".to_string())?;
            if slot_u64 > 3 {
                return Err(format!("set_party_slot: slot {slot_u64} out of range (0..=2 front, 3 reserve)"));
            }
            Ok(SaveEdit::SetPartySlot { chr, slot: slot_u64 as u8 })
        }
        "set_chest_flag" => {
            let id = v
                .get("id")
                .and_then(Value::as_str)
                .ok_or_else(|| "set_chest_flag: 'id' must be a string".to_string())?;
            if chest_by_id(id).is_none() {
                return Err(format!("unknown chest id '{id}'"));
            }
            let opened = v
                .get("opened")
                .and_then(Value::as_bool)
                .ok_or_else(|| "set_chest_flag: 'opened' must be a boolean".to_string())?;
            Ok(SaveEdit::SetChestFlag { id: id.to_string(), opened })
        }
        "reset_omega_minigame" => Ok(SaveEdit::ResetOmegaMinigame),
        "set_ronso_rage" => {
            let cmd_u64 = v
                .get("cmd")
                .and_then(Value::as_u64)
                .ok_or_else(|| "set_ronso_rage: 'cmd' must be a command id in 0x3068..=0x3073".to_string())?;
            let Ok(cmd) = u16::try_from(cmd_u64) else {
                return Err(format!("set_ronso_rage: command id {cmd_u64} out of range (0x3068..=0x3073)"));
            };
            if ronso_rage_byte_bit(cmd).is_none() {
                return Err(format!("set_ronso_rage: command id 0x{cmd:04x} is not a Ronso Rage (0x3068..=0x3073)"));
            }
            let unlocked = v
                .get("unlocked")
                .and_then(Value::as_bool)
                .ok_or_else(|| "set_ronso_rage: 'unlocked' must be a boolean".to_string())?;
            Ok(SaveEdit::SetRonsoRage { cmd, unlocked })
        }
        "set_room_flag" => {
            let map = v
                .get("map")
                .and_then(Value::as_u64)
                .and_then(|m| u16::try_from(m).ok())
                .ok_or_else(|| "set_room_flag: 'map' must be the room id the flags were read in".to_string())?;
            let save_offset = v
                .get("save_offset")
                .and_then(Value::as_u64)
                .and_then(|o| u32::try_from(o).ok())
                .ok_or_else(|| "set_room_flag: 'save_offset' must be a save block offset".to_string())?;
            let value = v
                .get("value")
                .and_then(Value::as_i64)
                .filter(|x| (-128..=255).contains(x))
                .ok_or_else(|| "set_room_flag: 'value' must be a byte (-128..=255)".to_string())?;
            let reload = match v.get("reload") {
                None | Some(Value::Null) => false,
                Some(r) => r.as_bool().ok_or_else(|| "set_room_flag: 'reload' must be a boolean".to_string())?,
            };
            Ok(SaveEdit::SetRoomFlag { map, save_offset, value: value as i32, reload })
        }
        "set_item_count" => items::parse_set_item_count(&v),
        "set_key_item" => items::parse_set_key_item(&v),
        "set_primer" => items::parse_set_primer(&v),
        "set_stat" => stats::parse_set_stat(&v),
        "set_ap" => stats::parse_set_ap(&v),
        "set_slv" => stats::parse_set_slv(&v),
        "set_kills" => stats::parse_set_kills(&v),
        "set_overdrive_mode" => stats::parse_set_overdrive_mode(&v),
        "set_overdrive_current" => stats::parse_set_overdrive_current(&v),
        "set_learned" => stats::parse_set_learned(&v),
        "set_gear_ability" => gear::parse_set_gear_ability(&v),
        "clear_gear_ability" => gear::parse_clear_gear_ability(&v),
        "set_gear_slots" => gear::parse_set_gear_slots(&v),
        "set_blitz_level" => blitz::parse_set_blitz_level(&v),
        "set_blitz_tech_learned" => blitz::parse_set_blitz_tech_learned(&v),
        "set_blitz_equipped" => blitz::parse_set_blitz_equipped(&v),
        _ => Err(format!("unknown save edit op '{op}'")),
    }
}

fn parse_chr(v: &Value) -> Result<u8, String> {
    let n = v
        .get("chr")
        .and_then(Value::as_u64)
        .ok_or_else(|| "chr must be 0..=6 (Tidus..Rikku)".to_string())?;
    if n >= u64::from(PARTY_MEMBERS) {
        return Err(format!("character index {n} out of range (0 Tidus .. 6 Rikku)"));
    }
    Ok(n as u8)
}

// ---- Save-block backend trait (live Exec vs unit-test VecMem) --------------------------------------------------

/// Minimal save-block interface so every rule is unit-tested in `VecMem` and runs identically on `Exec`.
pub trait SaveBackend {
    fn current_map(&mut self) -> u32;
    fn read_byte(&mut self, addr: u32) -> u8;
    fn write_byte(&mut self, addr: u32, val: u8);
    /// `MsSetSavePlyJoin(chr, on)` (`0x007869b0`).
    fn set_ply_join(&mut self, chr: u8, on: bool) -> Result<(), String>;
    /// `MsExchangeSaveParty(chr, slot)` (`0x00784d00`). Returns nonzero (`u32::MAX`) on success, 0 when refused.
    fn exchange_party(&mut self, chr: u8, slot: i32) -> Result<u32, String>;
    /// `TkMenuRefreshPartyList()` (`0x008aae10`): rebuilds `g_TkMenuPlayers` so the field menu reflects the save block.
    fn refresh_menu_party(&mut self) -> Result<(), String>;
    /// Lane B445: the running room's flags ([`crate::room_flags::current`]).
    fn room_flags(&mut self) -> Result<Vec<crate::room_flags::RoomFlag>, String>;
    /// Lane B445: re-enters the current room by `entrance` (B66 map jump at this frame boundary).
    fn reload_room(&mut self, map: u16, entrance: u8) -> Result<String, String>;
    /// `MsSaveItemUse(item, n)` (`0x00790550`): adds `n` (negative: uses) of item `0x2xxx` to the inventory the way
    /// the game does; 0, or -1 when nothing changed hands (slice 4).
    fn save_item_use(&mut self, item: u32, n: i32) -> Result<i32, String>;
    /// `MsImportantGet(id)` (`0x00790800`): 1 when key item `id` is held (slice 4).
    fn important_get(&mut self, id: u32) -> Result<u32, String>;
    /// `MsImportantSet(id)` (`0x00790930`): key item `id` held (slice 4).
    fn important_set(&mut self, id: u32) -> Result<(), String>;
    /// `MsImportantReset(id)` (`0x007907a0`): key item `id` no longer held; clears its bit only (slice 4).
    fn important_reset(&mut self, id: u32) -> Result<(), String>;
    /// `TkMsImportantSet(n)` (`0x0088e790`): `MsImportantSet(n)`, and for a primer `0xa004..=0xa01d` also its letter
    /// through `TOSetCollectBit(n - 0xa004)` (slice 4).
    fn tk_important_set(&mut self, id: u32) -> Result<(), String>;

    // ---- Slice 2 (lane B484): the party's and the aeons' attributes -------------------------------------------
    /// `MsMenuStatusNum(0, 0)` (`0x00790200`): the first `st_number.bin` record; `0` when there is none.
    fn status_records(&mut self) -> u32 {
        0
    }
    /// The `command.bin` record of `cmd` (`0` when the table has none).
    fn command_record(&mut self, _cmd: u16) -> u32 {
        0
    }
    /// The learned-command words character `chr` starts a new game with (the kernel's `ply_save.bin`), or `None`
    /// when the game's data cannot be read.
    fn starting_learned(&mut self, chr: u8) -> Option<[u16; 6]> {
        crate::classic::classic().ply_save_learned(chr)
    }
    /// The Overdrive counters character `chr` starts a new game with (the kernel's `ply_save.bin`), or `None`
    /// when the game's data cannot be read.
    fn limit_thresholds(&mut self, chr: u8) -> Option<[u16; 20]> {
        crate::classic::classic().ply_save_limit_thresholds("us", chr)
    }
    /// `MsSetSaveParam(chr)` (`0x007860f0`): the game works out the maximums, the stats and their clamps again.
    fn set_save_param(&mut self, _chr: u8) -> Result<(), String> {
        Err(unsupported("MsSetSaveParam"))
    }
    /// Character `chr`'s ten values before its own bonus and gear ([`stats::natural`]): the eight stats, then HP
    /// and MP.
    fn natural_base(&mut self, _chr: u8) -> Result<[i32; 10], String> {
        Err(unsupported("the character's values before the bonus"))
    }
    /// `MsGetNextAP(chr)` (`0x00784e90`): the AP the next S.Lv needs.
    fn next_ap(&mut self, _chr: u8) -> Result<i32, String> {
        Err(unsupported("MsGetNextAP"))
    }
    /// `MsSaveAddAP(chr, n)` (`0x00784610`): adds `n` AP the way the game rewards it.
    fn add_ap(&mut self, _chr: u8, _n: u32) -> Result<(), String> {
        Err(unsupported("MsSaveAddAP"))
    }
    /// `MsSetSaveCommand(chr, cmd, on)` (`0x00785c50`): learns or forgets one command.
    fn set_save_command(&mut self, _chr: u8, _cmd: u16, _on: bool) -> Result<(), String> {
        Err(unsupported("MsSetSaveCommand"))
    }
}

/// Why a [`SaveBackend`] that is not the game refuses a slice 2 edit.
fn unsupported(what: &str) -> String {
    format!("this save backend cannot call {what}")
}

struct ExecSave<'a>(&'a mut ffx_host::exec::Exec);

impl SaveBackend for ExecSave<'_> {
    fn current_map(&mut self) -> u32 {
        self.0.mem().read(crate::map_jump::CURRENT_MAP)
    }
    fn read_byte(&mut self, addr: u32) -> u8 {
        self.0.mem().read(addr)
    }
    fn write_byte(&mut self, addr: u32, val: u8) {
        self.0.mem().write(addr, val);
    }
    fn set_ply_join(&mut self, chr: u8, on: bool) -> Result<(), String> {
        self.0
            .call_cdecl(MS_SET_SAVE_PLY_JOIN, &[u32::from(chr), u32::from(on)])
            .map(|_| ())
            .map_err(|e| format!("MsSetSavePlyJoin failed: {e}"))
    }
    fn exchange_party(&mut self, chr: u8, slot: i32) -> Result<u32, String> {
        self.0
            .call_cdecl(MS_EXCHANGE_SAVE_PARTY, &[u32::from(chr), slot.cast_unsigned()])
            .map_err(|e| format!("MsExchangeSaveParty failed: {e}"))
    }
    fn refresh_menu_party(&mut self) -> Result<(), String> {
        self.0
            .call_cdecl(TK_MENU_REFRESH_PARTY_LIST, &[])
            .map(|_| ())
            .map_err(|e| format!("TkMenuRefreshPartyList failed: {e}"))
    }
    fn room_flags(&mut self) -> Result<Vec<crate::room_flags::RoomFlag>, String> {
        crate::room_flags::current(self.0.arena()).map(|(_, flags)| flags.as_ref().clone())
    }
    fn reload_room(&mut self, map: u16, entrance: u8) -> Result<String, String> {
        crate::map_jump::execute_on_game_thread(self.0, map, entrance)
    }
    fn save_item_use(&mut self, item: u32, n: i32) -> Result<i32, String> {
        self.0
            .call_cdecl(crate::cheats::MS_SAVE_ITEM_USE, &[item, n.cast_unsigned()])
            .map(u32::cast_signed)
            .map_err(|e| format!("MsSaveItemUse failed: {e}"))
    }
    fn important_get(&mut self, id: u32) -> Result<u32, String> {
        self.0.call_cdecl(items::MS_IMPORTANT_GET, &[id]).map_err(|e| format!("MsImportantGet failed: {e}"))
    }
    fn important_set(&mut self, id: u32) -> Result<(), String> {
        self.0.call_cdecl(items::MS_IMPORTANT_SET, &[id]).map(|_| ()).map_err(|e| format!("MsImportantSet failed: {e}"))
    }
    fn important_reset(&mut self, id: u32) -> Result<(), String> {
        self.0
            .call_cdecl(items::MS_IMPORTANT_RESET, &[id])
            .map(|_| ())
            .map_err(|e| format!("MsImportantReset failed: {e}"))
    }
    fn tk_important_set(&mut self, id: u32) -> Result<(), String> {
        self.0
            .call_cdecl(crate::cheats::TK_MS_IMPORTANT_SET, &[id])
            .map(|_| ())
            .map_err(|e| format!("TkMsImportantSet failed: {e}"))
    }
    fn status_records(&mut self) -> u32 {
        let mut mem = self.0.mem();
        ffx_battle::menu::bridge::ms_menu_status_num(&mut mem, 0, 0)
    }
    fn command_record(&mut self, cmd: u16) -> u32 {
        stats::excel_command(&self.0.mem(), cmd)
    }
    fn set_save_param(&mut self, chr: u8) -> Result<(), String> {
        self.0
            .call_cdecl(stats::MS_SET_SAVE_PARAM, &[u32::from(chr)])
            .map(|_| ())
            .map_err(|e| format!("MsSetSaveParam failed: {e}"))
    }
    fn natural_base(&mut self, chr: u8) -> Result<[i32; 10], String> {
        Ok(stats::natural(&self.0.mem(), chr))
    }
    fn next_ap(&mut self, chr: u8) -> Result<i32, String> {
        self.0
            .call_cdecl(stats::MS_GET_NEXT_AP, &[u32::from(chr)])
            .map(|ap| i32::try_from(ap).unwrap_or(i32::MAX))
            .map_err(|e| format!("MsGetNextAP failed: {e}"))
    }
    fn add_ap(&mut self, chr: u8, n: u32) -> Result<(), String> {
        self.0
            .call_cdecl(crate::cheats::MS_SAVE_ADD_AP, &[u32::from(chr), n])
            .map(|_| ())
            .map_err(|e| format!("MsSaveAddAP failed: {e}"))
    }
    fn set_save_command(&mut self, chr: u8, cmd: u16, on: bool) -> Result<(), String> {
        self.0
            .call_cdecl(crate::ability_curator::MS_SET_SAVE_COMMAND, &[u32::from(chr), u32::from(cmd), u32::from(on)])
            .map(|_| ())
            .map_err(|e| format!("MsSetSaveCommand failed: {e}"))
    }
}

fn read_front(save: &mut impl SaveBackend) -> [u8; FRONT_SLOTS] {
    [save.read_byte(IN_PARTY), save.read_byte(IN_PARTY + 1), save.read_byte(IN_PARTY + 2)]
}

fn read_reserve(save: &mut impl SaveBackend) -> [u8; RESERVE_SLOTS] {
    let mut out = [0xffu8; RESERVE_SLOTS];
    for (i, slot) in out.iter_mut().enumerate() {
        *slot = save.read_byte(OUT_PARTY + i as u32);
    }
    out
}

/// Compacts `IN_PARTY[0..3]` left so no `0xff` hole precedes an active front-line member (`TkMenuExchangePlayerPos`
/// indexes `IN_PARTY[0..party_mask]` directly). Writes only if already uncompacted.
fn compact_front(save: &mut impl SaveBackend) {
    let cur = read_front(save);
    let mut next = [0xffu8; 3];
    let mut n = 0usize;
    for c in cur {
        if c < PARTY_MEMBERS {
            next[n] = c;
            n += 1;
        }
    }
    for i in 0..3 {
        if next[i] != cur[i] {
            save.write_byte(IN_PARTY + i as u32, next[i]);
        }
    }
}

fn front_and_reserve_json(save: &mut impl SaveBackend) -> (Vec<Value>, Vec<u8>) {
    let front = read_front(save)
        .into_iter()
        .map(|c| if c < PARTY_MEMBERS { json!(c) } else { Value::Null })
        .collect();
    let reserve = read_reserve(save).into_iter().filter(|&c| c < PARTY_MEMBERS).collect();
    (front, reserve)
}

/// Applies one validated [`SaveEdit`] to `save`.
pub fn apply_edit(save: &mut impl SaveBackend, edit: &SaveEdit) -> Result<Value, String> {
    match edit {
        SaveEdit::SetPartyJoin { chr, can_join } => apply_party_join(save, *chr, *can_join),
        SaveEdit::SetPartySlot { chr, slot } => apply_party_slot(save, *chr, *slot),
        SaveEdit::SetChestFlag { id, opened } => apply_chest_flag(save, id, *opened),
        SaveEdit::ResetOmegaMinigame => apply_reset_omega_minigame(save),
        SaveEdit::SetRonsoRage { cmd, unlocked } => apply_ronso_rage(save, *cmd, *unlocked),
        SaveEdit::SetRoomFlag { map, save_offset, value, reload } => {
            apply_room_flag(save, *map, *save_offset, *value, *reload)
        }
        SaveEdit::SetItemCount { item, count } => items::apply_set_item_count(save, *item, *count),
        SaveEdit::SetKeyItem { id, held, confirm } => items::apply_set_key_item(save, *id, *held, *confirm),
        SaveEdit::SetPrimer { n, known } => items::apply_set_primer(save, *n, *known),
        SaveEdit::SetStat { chr, stat, value } => stats::apply_set_stat(save, *chr, *stat, *value),
        SaveEdit::SetAp { chr, ap } => stats::apply_set_ap(save, *chr, *ap),
        SaveEdit::SetSlv { chr, slv } => stats::apply_set_slv(save, *chr, *slv),
        SaveEdit::SetKills { chr, kills } => stats::apply_set_kills(save, *chr, *kills),
        SaveEdit::SetOverdriveMode { chr, mode, learned } => stats::apply_set_overdrive_mode(save, *chr, *mode, *learned),
        SaveEdit::SetOverdriveCurrent { chr, mode } => stats::apply_set_overdrive_current(save, *chr, *mode),
        SaveEdit::SetLearned { chr, cmd, learned } => stats::apply_set_learned(save, *chr, *cmd, *learned),
        SaveEdit::SetGearAbility { slot, index, ability } => gear::apply_set_gear_ability(save, *slot, *index, *ability),
        SaveEdit::ClearGearAbility { slot, index } => gear::apply_clear_gear_ability(save, *slot, *index),
        SaveEdit::SetGearSlots { slot, slots } => gear::apply_set_gear_slots(save, *slot, *slots),
        SaveEdit::SetBlitzLevel { player, level } => blitz::apply_set_blitz_level(save, *player, *level),
        SaveEdit::SetBlitzTechLearned { player, tech, learned } => {
            blitz::apply_set_blitz_tech_learned(save, *player, *tech, *learned)
        }
        SaveEdit::SetBlitzEquipped { player, slot, tech } => blitz::apply_set_blitz_equipped(save, *player, *slot, *tech),
    }
}

/// Lane B445: writes one listed room flag; refuses other rooms, unlisted offsets and out-of-range values. With
/// `reload`, the write and the room reload happen together or not at all.
fn apply_room_flag(
    save: &mut impl SaveBackend,
    map: u16,
    save_offset: u32,
    value: i32,
    reload: bool,
) -> Result<Value, String> {
    let current = save.current_map();
    if current != u32::from(map) {
        return Err(format!("the game is in room {current}, not room {map}; read the room's flags again"));
    }
    if crate::room_flags::is_shared_story_byte(save_offset) {
        return Err(format!("save+{save_offset:#x} is a story flag other rooms also use; it cannot be set here"));
    }
    let flags = save.room_flags()?;
    let Some(flag) = crate::room_flags::find(&flags, save_offset) else {
        return Err(format!("save+{save_offset:#x} is not a door, gate or lift flag of room {map}"));
    };
    let range = if flag.signed { -128..=127 } else { 0..=255 };
    if !range.contains(&value) {
        return Err(format!("value {value} does not fit save+{save_offset:#x} ({:?})", range));
    }
    let addr = SAVE_DATA_BASE + save_offset;
    let before = save.read_byte(addr);
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
    let byte = value as u8;
    if before != byte {
        save.write_byte(addr, byte);
    }
    let after = save.read_byte(addr);
    let as_value = |b: u8| if flag.signed { i32::from(b.cast_signed()) } else { i32::from(b) };
    let reloaded = if reload {
        let entrance = save.read_byte(SAVE_DATA_BASE + crate::room_flags::SAVE_ENTRANCE);
        match save.reload_room(map, entrance) {
            Ok(text) => Some(text),
            Err(e) => {
                // all or nothing: a refused reload (fade, dialog, effect, no field control) puts the byte back
                if after != before {
                    save.write_byte(addr, before);
                }
                return Err(format!("the room cannot reload now, so the flag was not changed: {e}"));
            }
        }
    } else {
        None
    };
    Ok(json!({
        "ok": true,
        "op": "set_room_flag",
        "map": map,
        "save_offset": save_offset,
        "label": flag.label(),
        "value_before": as_value(before),
        "value_after": as_value(after),
        "changed": before != after,
        "reloaded": reloaded.is_some(),
        "reload_needed": !reload,
    }))
}

fn apply_party_join(save: &mut impl SaveBackend, chr: u8, can_join: bool) -> Result<Value, String> {
    if chr >= PARTY_MEMBERS {
        return Err(format!("character index {chr} out of range"));
    }
    let name = PARTY_NAMES[usize::from(chr)];
    let flags = save.read_byte(ply(chr) + PLY_FLAGS);
    let before = (flags & PLY_FLAG_JOIN) != 0;
    if !can_join {
        if (flags & PLY_FLAG_FIX) != 0 {
            return Err(format!("{name} is fixed in the party"));
        }
        if (flags & PLY_FLAG_LEFT) != 0 {
            return Err(format!("{name} cannot leave during this event"));
        }
        let front = read_front(save);
        let in_front = front.contains(&chr);
        let front_count = front.iter().filter(|&&c| c < PARTY_MEMBERS).count();
        if in_front && front_count <= 1 {
            return Err("the front line must keep at least one member".into());
        }
    }
    if before != can_join {
        save.set_ply_join(chr, can_join)?;
        if !can_join {
            compact_front(save);
        }
        save.refresh_menu_party()?;
    }
    let after = (save.read_byte(ply(chr) + PLY_FLAGS) & PLY_FLAG_JOIN) != 0;
    let (front, reserve) = front_and_reserve_json(save);
    Ok(json!({
        "ok": true,
        "op": "set_party_join",
        "chr": chr,
        "name": name,
        "can_join_before": before,
        "can_join_after": after,
        "changed": before != after,
        "front": front,
        "reserve": reserve,
    }))
}

fn apply_party_slot(save: &mut impl SaveBackend, chr: u8, target_slot: u8) -> Result<Value, String> {
    if chr >= PARTY_MEMBERS {
        return Err(format!("character index {chr} out of range"));
    }
    if target_slot > 3 {
        return Err(format!("slot {target_slot} out of range"));
    }
    let name = PARTY_NAMES[usize::from(chr)];
    let flags = save.read_byte(ply(chr) + PLY_FLAGS);
    if (flags & PLY_FLAG_JOIN) == 0 {
        return Err(format!("{name} is not available to join the party"));
    }
    if (flags & PLY_FLAG_FIX) != 0 {
        return Err(format!("{name} is fixed in the party"));
    }

    let front = read_front(save);
    let reserve = read_reserve(save);
    let mut changed = false;

    if target_slot < 3 {
        let desired = usize::from(target_slot);
        let eff = if front[desired] >= PARTY_MEMBERS {
            front.iter().position(|&c| c >= PARTY_MEMBERS).unwrap_or(desired)
        } else {
            desired
        };
        let already_last_in_front = front[eff] >= PARTY_MEMBERS
            && front.iter().position(|&c| c == chr).is_some_and(|pos| {
                front.iter().rposition(|&c| c < PARTY_MEMBERS) == Some(pos)
            });
        if front[eff] != chr && !already_last_in_front {
            let other = front[eff];
            if other < PARTY_MEMBERS {
                let other_flags = save.read_byte(ply(other) + PLY_FLAGS);
                if (other_flags & PLY_FLAG_FIX) != 0 {
                    return Err(format!("{} is fixed in that slot", PARTY_NAMES[usize::from(other)]));
                }
            }
            let rc = save.exchange_party(chr, eff as i32)?;
            if rc == 0 {
                return Err("the game refused the party swap".into());
            }
            compact_front(save);
            changed = read_front(save) != front || read_reserve(save) != reserve;
            if changed {
                save.refresh_menu_party()?;
            }
        }
    } else if front.contains(&chr) {
        let front_count = front.iter().filter(|&&c| c < PARTY_MEMBERS).count();
        if front_count <= 1 {
            return Err("the front line must keep at least one member".into());
        }
        let Some(free_res) = reserve.iter().position(|&c| c == 0xff || c > 7) else {
            return Err("no free reserve slot".into());
        };
        let rc = save.exchange_party(chr, (free_res + 3) as i32)?;
        if rc == 0 {
            return Err("the game refused moving to reserve".into());
        }
        compact_front(save);
        save.refresh_menu_party()?;
        changed = true;
    } else if !reserve.contains(&chr) {
        let Some(free_res) = reserve.iter().position(|&c| c == 0xff || c > 7) else {
            return Err("no free reserve slot".into());
        };
        save.write_byte(OUT_PARTY + free_res as u32, chr);
        save.refresh_menu_party()?;
        changed = true;
    }

    let final_front = read_front(save);
    let actual_slot = final_front
        .iter()
        .position(|&c| c == chr)
        .map_or(3u8, |pos| pos as u8);
    let (front_after, reserve_after) = front_and_reserve_json(save);
    Ok(json!({
        "ok": true,
        "op": "set_party_slot",
        "chr": chr,
        "name": name,
        "slot": actual_slot,
        "changed": changed,
        "front": front_after,
        "reserve": reserve_after,
    }))
}

fn apply_chest_flag(save: &mut impl SaveBackend, id: &str, opened: bool) -> Result<Value, String> {
    let Some(entry) = chest_by_id(id) else {
        return Err(format!("unknown chest id '{id}'"));
    };
    let addr = SAVE_DATA_BASE + entry.save_offset;
    let old = save.read_byte(addr);
    let opened_before = (old & entry.bit_mask) != 0;
    let new = if opened { old | entry.bit_mask } else { old & !entry.bit_mask };
    if new != old {
        save.write_byte(addr, new);
    }
    let opened_after = (save.read_byte(addr) & entry.bit_mask) != 0;
    let reload_needed = save.current_map() == u32::from(entry.map_id);
    Ok(json!({
        "ok": true,
        "op": "set_chest_flag",
        "id": entry.id,
        "room": entry.room,
        "label": entry.label,
        "minigame": entry.minigame,
        "opened_before": opened_before,
        "opened_after": opened_after,
        "changed": opened_before != opened_after,
        "reload_needed": reload_needed,
    }))
}

fn apply_reset_omega_minigame(save: &mut impl SaveBackend) -> Result<Value, String> {
    let addr = SAVE_DATA_BASE + OMEGA_FLAGS_OFFSET;
    let old = save.read_byte(addr);
    let bits_before = old & OMEGA_MINIGAME_CLUSTER_MASK;
    let new = old & !OMEGA_MINIGAME_CLUSTER_MASK;
    if new != old {
        save.write_byte(addr, new);
    }
    let bits_after = save.read_byte(addr) & OMEGA_MINIGAME_CLUSTER_MASK;
    let reload_needed = save.current_map() == u32::from(OMEG00_MAP);
    Ok(json!({
        "ok": true,
        "op": "reset_omega_minigame",
        "bits_before": bits_before,
        "bits_after": bits_after,
        "changed": bits_before != bits_after,
        "reload_needed": reload_needed,
    }))
}

fn apply_ronso_rage(save: &mut impl SaveBackend, cmd: u16, unlocked: bool) -> Result<Value, String> {
    let Some((save_offset, bit_mask)) = ronso_rage_byte_bit(cmd) else {
        return Err(format!("command id 0x{cmd:04x} is not a Ronso Rage (0x3068..=0x3073)"));
    };
    if !unlocked && is_starting_ronso_rage(cmd) {
        return Err("starting Ronso Rages cannot be locked".into());
    }
    let addr = SAVE_DATA_BASE + save_offset;
    let old = save.read_byte(addr);
    let unlocked_before = (old & bit_mask) != 0;
    let new = if unlocked { old | bit_mask } else { old & !bit_mask };
    if new != old {
        save.write_byte(addr, new);
    }
    let unlocked_after = (save.read_byte(addr) & bit_mask) != 0;
    Ok(json!({
        "ok": true,
        "op": "set_ronso_rage",
        "cmd": cmd,
        "starting": is_starting_ronso_rage(cmd),
        "unlocked_before": unlocked_before,
        "unlocked_after": unlocked_after,
        "changed": unlocked_before != unlocked_after,
        "save_offset": save_offset,
        "bit_mask": bit_mask,
    }))
}

/// Runs one queued [`SaveEdit`] on the game thread at a frame boundary: re-checks [`gate`], applies the edit, logs
/// one line, and returns the JSON result string.
pub(crate) fn run(exec: &mut ffx_host::exec::Exec, edit: &SaveEdit) -> String {
    if let Some(why) = gate(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let mut backend = ExecSave(exec);
    match apply_edit(&mut backend, edit) {
        Ok(v) => {
            eprintln!("ffx save_editor: applied {edit:?}: {v}");
            v.to_string()
        }
        Err(e) => {
            eprintln!("ffx save_editor: refused {edit:?}: {e}");
            json!({ "ok": false, "error": e }).to_string()
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::VecMem;
    use std::collections::HashMap;

    struct MapSource(HashMap<u32, u8>);

    impl MapSource {
        fn field_ready() -> Self {
            use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
            let mut m = Self(HashMap::new());
            m.u32(CURRENT_MAP, u32::from(OMEG00_MAP));
            m.u8(BATTLE, 0);
            m.u8(BATTLE_PENDING, 0);
            m.u32(MENU_ACTIVE_MASK, 0);
            m.u32(MENU_RESERVE, u32::MAX);
            m.u32(SPHERE_GRID_RUNNING, 0);
            m.u32(SAVE_MACHINE_STATE, 0);
            m.u32(SAVE_SCREEN_STATE, 0);
            m.u32(SAVE_SCREEN_IS_SAVE, 0);
            m.u32(JUMP_REQUEST, 0);
            m.u32(MENU_ENABLED_GLOBAL, 1);
            m.u8(CTRL_WORKS, 0x03);
            m.u8(CTRL_WORKS + 1, 0x10);
            m.u8(CTRL_WORKS + 2, 0x00);
            m.u8(CTRL_WORKS + 3, 0x00);
            m
        }
        fn u8(&mut self, a: u32, v: u8) {
            self.0.insert(a, v);
        }
        fn u32(&mut self, a: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.0.insert(a + i as u32, b);
            }
        }
    }

    impl Source for MapSource {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, slot) in out.iter_mut().enumerate() {
                let Some(&b) = self.0.get(&(addr + i as u32)) else {
                    return false;
                };
                *slot = b;
            }
            true
        }
    }

    struct MemBackend {
        mem: VecMem,
        map: u32,
        menu_refreshes: u32,
        room_flags: Option<Vec<crate::room_flags::RoomFlag>>,
        reloads: Vec<(u16, u8)>,
        /// Lane B445 review: the map-jump gate's refusal (a fade, a dialog, no field control), if any.
        reload_refusal: Option<String>,
    }

    impl MemBackend {
        fn new(map: u32) -> Self {
            let mut mem = VecMem::new(0x0110_0000, 0x0080_0000);
            items::test_support::install_kernel_tables(&mut mem);
            for k in 0..TOTAL_PARTY_SLOTS {
                mem.write(IN_PARTY + k, 0xffu8);
            }
            // Start with Tidus (0), Yuna (1), Wakka (4) in front; Auron (2) in reserve.
            mem.write(IN_PARTY, 0u8);
            mem.write(IN_PARTY + 1, 1u8);
            mem.write(IN_PARTY + 2, 4u8);
            mem.write(OUT_PARTY, 2u8);
            for chr in [0u8, 1, 2, 4] {
                mem.write(ply(chr) + PLY_FLAGS, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
            }
            Self { mem, map, menu_refreshes: 0, room_flags: None, reloads: Vec::new(), reload_refusal: None }
        }
    }

    impl SaveBackend for MemBackend {
        fn current_map(&mut self) -> u32 {
            self.map
        }
        fn read_byte(&mut self, addr: u32) -> u8 {
            self.mem.read(addr)
        }
        fn write_byte(&mut self, addr: u32, val: u8) {
            self.mem.write(addr, val);
        }
        fn set_ply_join(&mut self, chr: u8, on: bool) -> Result<(), String> {
            let local = 0x0180_0000u32;
            let mut call = |m: &mut VecMem, sym: u32, args: &[u32]| -> u32 {
                if sym == ffx_battle::minor::bridge::MS_GET_SAVE_PLY_LEFT {
                    let c = args[0] & 0xff;
                    let f: u8 = m.read(PLY_SAVE + c * PLY_SAVE_SIZE + PLY_FLAGS);
                    u32::from((f >> 1) & 1)
                } else {
                    0
                }
            };
            ffx_battle::minor::bridge::ms_set_save_ply_join(&mut self.mem, &mut call, u32::from(chr), u32::from(on), local);
            Ok(())
        }
        fn exchange_party(&mut self, chr: u8, slot: i32) -> Result<u32, String> {
            Ok(ffx_battle::save::bridge::ms_exchange_save_party(&mut self.mem, u32::from(chr), slot))
        }
        fn refresh_menu_party(&mut self) -> Result<(), String> {
            let count_scratch = 0x0180_0010u32;
            struct PL;
            impl ffx_system::tolib::bridge::PlayerList<VecMem> for PL {
                fn in_party(&mut self, mem: &mut VecMem, count: u32) -> u32 {
                    ffx_battle::save::bridge::ms_get_save_in_party(mem, count)
                }
                fn out_party(&mut self, mem: &mut VecMem, count: u32) -> u32 {
                    ffx_battle::save::bridge::ms_get_save_out_party(mem, count)
                }
                fn joined(&mut self, mem: &mut VecMem, chr: u32) -> u32 {
                    ffx_battle::save::bridge::ms_get_save_ply_joined(mem, chr)
                }
            }
            ffx_system::tolib::bridge::player_list_init(&mut self.mem, 0, count_scratch, &mut PL);
            self.menu_refreshes += 1;
            Ok(())
        }
        fn room_flags(&mut self) -> Result<Vec<crate::room_flags::RoomFlag>, String> {
            self.room_flags.clone().ok_or_else(|| "no event script is running".to_string())
        }
        fn reload_room(&mut self, map: u16, entrance: u8) -> Result<String, String> {
            if let Some(why) = &self.reload_refusal {
                return Err(why.clone());
            }
            self.reloads.push((map, entrance));
            Ok(format!("map jump queued: room {map} entrance {entrance}"))
        }
        fn save_item_use(&mut self, item: u32, n: i32) -> Result<i32, String> {
            Ok(items::test_support::ms_save_item_use(&mut self.mem, item, n))
        }
        fn important_get(&mut self, id: u32) -> Result<u32, String> {
            Ok(items::test_support::ms_important_get(&self.mem, id))
        }
        fn important_set(&mut self, id: u32) -> Result<(), String> {
            items::test_support::ms_important_set(&mut self.mem, id);
            Ok(())
        }
        fn important_reset(&mut self, id: u32) -> Result<(), String> {
            items::test_support::ms_important_reset(&mut self.mem, id);
            Ok(())
        }
        fn tk_important_set(&mut self, id: u32) -> Result<(), String> {
            items::test_support::tk_ms_important_set(&mut self.mem, id);
            Ok(())
        }
    }

    #[test]
    fn gate_refuses_every_unsafe_state_and_allows_free_field() {
        use crate::map_jump::{
            ATTRACT_MAP, BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE,
            OPENING_MAP, TITLE_MAP,
        };
        assert_eq!(gate(&MapSource::field_ready()), None);
        assert_eq!(gate(&MapSource(HashMap::new())), Some("the game is not running"));

        for m_id in [0, TITLE_MAP, OPENING_MAP, ATTRACT_MAP] {
            let mut s = MapSource::field_ready();
            s.u32(CURRENT_MAP, m_id);
            assert_eq!(gate(&s), Some("no game is loaded"), "map {m_id}");
        }
        for addr in [BATTLE, BATTLE_PENDING] {
            let mut s = MapSource::field_ready();
            s.u8(addr, 1);
            assert_eq!(gate(&s), Some("not in battle"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u32(MENU_ACTIVE_MASK, 2);
            assert_eq!(gate(&s), Some("not while a game menu is open"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u32(MENU_RESERVE, 0);
            assert_eq!(gate(&s), Some("not while a game menu is open"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u32(SPHERE_GRID_RUNNING, 1);
            assert_eq!(gate(&s), Some("not while the sphere grid is open"));
        }
        for st in [1u32, 6, 0xb, 0x11, 0x15, 0x1b] {
            let mut s = MapSource::field_ready();
            s.u32(SAVE_MACHINE_STATE, st);
            assert_eq!(gate(&s), Some("not while the save screen is open or a save is written or loaded"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u32(SAVE_SCREEN_STATE, 1);
            s.u32(SAVE_SCREEN_IS_SAVE, 1);
            assert_eq!(gate(&s), Some("not while the save screen is open or a save is written or loaded"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u32(JUMP_REQUEST, 1);
            assert_eq!(gate(&s), Some("not during a room change"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u32(MENU_ENABLED_GLOBAL, 0);
            assert_eq!(gate(&s), Some("not during a cutscene or while the menu is locked"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u8(CTRL_WORKS, 0x01);
            assert_eq!(gate(&s), Some("not during a cutscene or while the menu is locked"));
        }
        {
            let mut s = MapSource::field_ready();
            s.u8(CTRL_WORKS + 1, 0x00);
            assert_eq!(gate(&s), Some("not during a cutscene or while the menu is locked"));
        }
        for (off, val) in [(1u32, 0x14u8), (2, 0x20), (3, 0x01), (3, 0x80)] {
            let mut s = MapSource::field_ready();
            s.u8(CTRL_WORKS + off, val);
            assert_eq!(gate(&s), Some("not during a cutscene or while the menu is locked"));
        }
    }

    #[test]
    fn party_join_toggle_updates_exact_bytes_compacts_front_and_refreshes_menu() {
        let mut b = MemBackend::new(70);
        let r = apply_edit(&mut b, &SaveEdit::SetPartyJoin { chr: 1, can_join: false }).expect("remove Yuna");
        assert_eq!(r["can_join_before"], true);
        assert_eq!(r["can_join_after"], false);
        assert_eq!(b.read_byte(ply(1) + PLY_FLAGS), PLY_FLAG_JOINED);
        assert_eq!(read_front(&mut b), [0, 4, 0xff]);
        assert_eq!(b.menu_refreshes, 1);
        let menu_p = ffx_system::tolib::bridge::PLAYER_MENU;
        assert_eq!(b.mem.read::<u32>(menu_p + 0x10), 2);
        assert_eq!(b.mem.read::<u32>(menu_p + 0x08), 3);
        assert_eq!(b.mem.read::<u32>(menu_p + 0x0c), 4);
        assert_eq!(b.mem.read::<u8>(menu_p), 0);
        assert_eq!(b.mem.read::<u8>(menu_p + 1), 4);
        assert_eq!(b.mem.read::<u8>(menu_p + 2), 2);
        assert_eq!(b.mem.read::<u8>(menu_p + 3), 1);

        let r2 = apply_edit(&mut b, &SaveEdit::SetPartyJoin { chr: 6, can_join: true }).expect("add Rikku");
        assert_eq!(r2["can_join_before"], false);
        assert_eq!(r2["can_join_after"], true);
        assert_eq!(b.read_byte(ply(6) + PLY_FLAGS), PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        assert!(read_reserve(&mut b).contains(&6));
        assert_eq!(b.mem.read::<u32>(menu_p + 0x08), 4);
    }

    #[test]
    fn party_rules_refuse_fixed_left_and_last_frontline() {
        let mut b = MemBackend::new(70);
        b.write_byte(ply(1) + PLY_FLAGS, PLY_FLAG_JOIN | PLY_FLAG_JOINED | PLY_FLAG_FIX);
        assert!(apply_edit(&mut b, &SaveEdit::SetPartyJoin { chr: 1, can_join: false }).unwrap_err().contains("fixed"));
        assert!(apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 1, slot: 3 }).unwrap_err().contains("fixed"));
        assert!(apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 2, slot: 1 }).unwrap_err().contains("fixed"));

        b.write_byte(ply(4) + PLY_FLAGS, PLY_FLAG_JOIN | PLY_FLAG_JOINED | PLY_FLAG_LEFT);
        assert!(apply_edit(&mut b, &SaveEdit::SetPartyJoin { chr: 4, can_join: false }).unwrap_err().contains("event"));

        b.write_byte(ply(1) + PLY_FLAGS, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        b.write_byte(ply(4) + PLY_FLAGS, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 1, slot: 3 }).expect("Yuna to reserve");
        apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 4, slot: 3 }).expect("Wakka to reserve");
        assert_eq!(read_front(&mut b), [0, 0xff, 0xff]);
        assert!(apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 0, slot: 3 }).unwrap_err().contains("at least one"));
        assert!(apply_edit(&mut b, &SaveEdit::SetPartyJoin { chr: 0, can_join: false }).unwrap_err().contains("at least one"));

        assert!(apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 5, slot: 1 }).unwrap_err().contains("not available"));
    }

    #[test]
    fn party_slot_swap_and_reserve_preserve_compaction() {
        let mut b = MemBackend::new(70);
        apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 2, slot: 1 }).expect("Auron to front 1");
        assert_eq!(read_front(&mut b), [0, 2, 4]);
        assert!(read_reserve(&mut b).contains(&1));
        assert!(!read_reserve(&mut b).contains(&2));

        apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 2, slot: 3 }).expect("Auron to reserve");
        assert_eq!(read_front(&mut b), [0, 4, 0xff]);
        assert!(read_reserve(&mut b).contains(&2));

        // Moving the last occupied front member onto an empty front slot must be a no-op (not swap+recompact)
        let refreshes = b.menu_refreshes;
        let noop = apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 4, slot: 2 }).expect("Wakka to empty slot 2");
        assert_eq!(noop["changed"], false);
        assert_eq!(noop["slot"], 1);
        assert_eq!(read_front(&mut b), [0, 4, 0xff]);
        assert_eq!(b.menu_refreshes, refreshes);

        // Moving an earlier front member onto an empty slot compacts to the end of the front line
        let moved = apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 0, slot: 2 }).expect("Tidus to empty slot 2");
        assert_eq!(moved["changed"], true);
        assert_eq!(moved["slot"], 1);
        assert_eq!(read_front(&mut b), [4, 0, 0xff]);

        // Sole front member moved to slots 1 or 2 stays at slot 0 with changed=false
        apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 0, slot: 3 }).expect("Tidus to reserve");
        assert_eq!(read_front(&mut b), [4, 0xff, 0xff]);
        let refreshes2 = b.menu_refreshes;
        let sole = apply_edit(&mut b, &SaveEdit::SetPartySlot { chr: 4, slot: 2 }).expect("sole front to slot 2");
        assert_eq!(sole["changed"], false);
        assert_eq!(sole["slot"], 0);
        assert_eq!(b.menu_refreshes, refreshes2);
    }

    #[test]
    fn read_sections_return_none_without_game_and_reject_unknown() {
        use crate::map_jump::{ATTRACT_MAP, CURRENT_MAP, OPENING_MAP, TITLE_MAP};
        assert!(read_section(&MapSource(HashMap::new()), "party").unwrap().is_none());
        for map in [0, TITLE_MAP, OPENING_MAP, ATTRACT_MAP] {
            let mut s = MapSource::field_ready();
            s.u32(CURRENT_MAP, map);
            assert!(read_party_json(&s).is_none(), "party on map {map}");
            assert!(read_omega_json(&s).is_none(), "omega on map {map}");
            assert!(read_ronso_json(&s).is_none(), "ronso on map {map}");
        }
        assert!(read_section(&MapSource::field_ready(), "bogus").is_err());
    }

    /// Lane B445: a Via Purifico-like room with one gate flag at `save + 0x1f8` (unsigned, one-way).
    fn purifico_flags() -> Vec<crate::room_flags::RoomFlag> {
        use crate::room_flags::{Reader, RoomFlag, Writer};
        vec![RoomFlag {
            save_offset: 0x1f8,
            var_offset: 0xc,
            signed: false,
            readers: vec![Reader {
                worker: 21,
                kind: 1,
                object: Some(8),
                equal: true,
                value: 1,
                effects: vec!["SetPos".into(), "IdSetMapTable 48=1".into()],
            }],
            writers: vec![Writer { worker: 65, kind: 5, value: Some(1) }],
        }]
    }

    #[test]
    fn room_flag_edit_writes_one_listed_byte_and_reports_it() {
        let mut b = MemBackend::new(198);
        b.room_flags = Some(purifico_flags());
        b.mem.write(SAVE_DATA_BASE + 0x1f8, 1u8);
        b.mem.write(SAVE_DATA_BASE + 0x1f7, 0x5au8);
        b.mem.write(SAVE_DATA_BASE + 0x1f9, 0xa5u8);
        let r = apply_edit(&mut b, &SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: 0, reload: false })
            .expect("listed flag");
        assert_eq!(r["op"], "set_room_flag");
        assert_eq!(r["value_before"], 1);
        assert_eq!(r["value_after"], 0);
        assert_eq!(r["changed"], true);
        assert_eq!(r["reload_needed"], true);
        assert_eq!(r["reloaded"], false);
        assert_eq!(r["label"], "Map group 8");
        assert_eq!(b.mem.read::<u8>(SAVE_DATA_BASE + 0x1f8), 0);
        assert_eq!(b.mem.read::<u8>(SAVE_DATA_BASE + 0x1f7), 0x5a, "neighbours untouched");
        assert_eq!(b.mem.read::<u8>(SAVE_DATA_BASE + 0x1f9), 0xa5, "neighbours untouched");
        assert!(b.reloads.is_empty());
    }

    #[test]
    fn room_flag_edit_with_reload_reenters_by_the_save_entrance() {
        let mut b = MemBackend::new(198);
        b.room_flags = Some(purifico_flags());
        b.mem.write(SAVE_DATA_BASE + 0x1f8, 1u8);
        b.mem.write(SAVE_DATA_BASE + crate::room_flags::SAVE_ENTRANCE, 2u8);
        let r = apply_edit(&mut b, &SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: 0, reload: true })
            .expect("listed flag");
        assert_eq!(r["reloaded"], true);
        assert_eq!(r["reload_needed"], false);
        assert_eq!(b.reloads, vec![(198, 2)]);
    }

    #[test]
    fn room_flag_edit_with_a_refused_reload_writes_nothing() {
        // Review B445: a reload the map-jump gate refuses (fade, dialog, effect, no field control) must not leave the
        // flag changed behind an error.
        let mut b = MemBackend::new(198);
        b.room_flags = Some(purifico_flags());
        b.mem.write(SAVE_DATA_BASE + 0x1f8, 1u8);
        b.reload_refusal = Some("a screen fade is running".into());
        let err = apply_edit(&mut b, &SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: 0, reload: true })
            .expect_err("reload refused");
        assert!(err.contains("fade"), "{err}");
        assert_eq!(b.mem.read::<u8>(SAVE_DATA_BASE + 0x1f8), 1, "the flag stays as it was");
        assert!(b.reloads.is_empty());
    }

    #[test]
    fn room_flag_edit_refuses_other_rooms_unlisted_offsets_and_bad_values() {
        let mut b = MemBackend::new(198);
        // even if a list carried Mi'ihen's shared story counter (save + 0x285), the edit refuses it
        let mut flags = purifico_flags();
        let mut story = flags[0].clone();
        story.save_offset = 0x285;
        story.var_offset = 0x99;
        flags.push(story);
        b.room_flags = Some(flags);
        let before: Vec<u8> = (0..0x1000u32).map(|i| b.mem.read::<u8>(SAVE_DATA_BASE + i)).collect();
        for (edit, why) in [
            (SaveEdit::SetRoomFlag { map: 197, save_offset: 0x1f8, value: 0, reload: false }, "room"),
            (SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f7, value: 1, reload: false }, "not a door"),
            (SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: -1, reload: false }, "does not fit"),
            (SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: 256, reload: false }, "does not fit"),
            (SaveEdit::SetRoomFlag { map: 198, save_offset: 0x285, value: 0, reload: false }, "story flag"),
        ] {
            let err = apply_edit(&mut b, &edit).expect_err("refused");
            assert!(err.contains(why), "{edit:?}: {err}");
        }
        b.room_flags = None;
        let err = apply_edit(&mut b, &SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: 0, reload: false })
            .expect_err("no script");
        assert!(err.contains("no event script"), "{err}");
        let after: Vec<u8> = (0..0x1000u32).map(|i| b.mem.read::<u8>(SAVE_DATA_BASE + i)).collect();
        assert_eq!(before, after, "a refused edit writes nothing");
        assert!(b.reloads.is_empty());
    }

    #[test]
    fn parse_set_room_flag_validates_fields() {
        assert_eq!(
            parse_edit(r#"{"op":"set_room_flag","map":198,"save_offset":504,"value":0}"#).unwrap(),
            SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: 0, reload: false }
        );
        assert_eq!(
            parse_edit(r#"{"op":"set_room_flag","map":198,"save_offset":504,"value":1,"reload":true}"#).unwrap(),
            SaveEdit::SetRoomFlag { map: 198, save_offset: 0x1f8, value: 1, reload: true }
        );
        for bad in [
            r#"{"op":"set_room_flag","save_offset":504,"value":0}"#,
            r#"{"op":"set_room_flag","map":198,"value":0}"#,
            r#"{"op":"set_room_flag","map":198,"save_offset":504}"#,
            r#"{"op":"set_room_flag","map":198,"save_offset":504,"value":300}"#,
            r#"{"op":"set_room_flag","map":70000,"save_offset":504,"value":0}"#,
            r#"{"op":"set_room_flag","map":198,"save_offset":504,"value":0,"reload":"yes"}"#,
        ] {
            assert!(parse_edit(bad).is_err(), "{bad}");
        }
    }

    #[test]
    fn room_flags_section_is_none_without_game() {
        use crate::map_jump::{CURRENT_MAP, TITLE_MAP};
        assert!(read_section(&MapSource(HashMap::new()), "room_flags").unwrap().is_none());
        let mut s = MapSource::field_ready();
        s.u32(CURRENT_MAP, TITLE_MAP);
        assert!(read_section(&s, "room_flags").unwrap().is_none());
        // A field with no readable event script answers ready=false with the reason, not an error.
        let v = read_section(&MapSource::field_ready(), "room_flags").unwrap().expect("loaded");
        assert_eq!(v["ready"], false);
        assert!(v["reason"].as_str().is_some_and(|r| !r.is_empty()), "{v}");
        assert_eq!(v["flags"], json!([]));
    }

    #[test]
    fn omega_chest_flags_write_only_the_single_named_bit() {
        let mut b = MemBackend::new(u32::from(OMEG00_MAP));
        const SAVE_LEN: usize = 0x68c0;
        let read_block = |mem: &VecMem| -> Vec<u8> {
            (0..SAVE_LEN).map(|i| mem.read::<u8>(SAVE_DATA_BASE + i as u32)).collect()
        };
        for c in OMEGA_CHESTS {
            let before = read_block(&b.mem);
            let r_open = apply_edit(&mut b, &SaveEdit::SetChestFlag { id: c.id.into(), opened: true })
                .expect("open chest");
            assert_eq!(r_open["opened_before"], false);
            assert_eq!(r_open["opened_after"], true);
            assert_eq!(r_open["reload_needed"], c.map_id == OMEG00_MAP);
            let after_open = read_block(&b.mem);
            for i in 0..SAVE_LEN {
                if i == c.save_offset as usize {
                    assert_eq!(after_open[i], before[i] | c.bit_mask, "chest {}", c.id);
                } else {
                    assert_eq!(after_open[i], before[i], "unexpected byte diff at +0x{i:x} for {}", c.id);
                }
            }
            let r_close = apply_edit(&mut b, &SaveEdit::SetChestFlag { id: c.id.into(), opened: false })
                .expect("close chest");
            assert_eq!(r_close["opened_before"], true);
            assert_eq!(r_close["opened_after"], false);
            let after_close = read_block(&b.mem);
            assert_eq!(after_close, before, "closing {} must restore every byte", c.id);
        }
        assert!(apply_edit(&mut b, &SaveEdit::SetChestFlag { id: "no_such_chest".into(), opened: true }).is_err());
    }

    #[test]
    fn omega_minigame_reset_writes_only_cluster_bits_in_save_block() {
        let mut b = MemBackend::new(u32::from(OMEG00_MAP));
        const SAVE_LEN: usize = 0x68c0;
        // Set intro (0x01), Ultima (0x02), Omega (0x04), all 4 minigame clusters (0x78), and Center chest (0x80) = 0xff.
        b.write_byte(SAVE_DATA_BASE + OMEGA_FLAGS_OFFSET, 0xff);
        let before: Vec<u8> = (0..SAVE_LEN).map(|i| b.mem.read::<u8>(SAVE_DATA_BASE + i as u32)).collect();

        let r_rst = apply_edit(&mut b, &SaveEdit::ResetOmegaMinigame).expect("reset minigame");
        assert_eq!(r_rst["bits_before"], OMEGA_MINIGAME_CLUSTER_MASK);
        assert_eq!(r_rst["bits_after"], 0);
        assert_eq!(r_rst["changed"], true);
        assert_eq!(r_rst["reload_needed"], true);
        for (i, &prev) in before.iter().enumerate() {
            let cur = b.mem.read::<u8>(SAVE_DATA_BASE + i as u32);
            if i == OMEGA_FLAGS_OFFSET as usize {
                assert_eq!(cur, 0x87, "only minigame cluster bits 3..=6 cleared (0x01|0x02|0x04|0x80 kept)");
            } else {
                assert_eq!(cur, prev, "unexpected byte diff at +0x{i:x}");
            }
        }
    }

    #[test]
    fn parse_edit_validates_inputs() {
        assert_eq!(
            parse_edit(r#"{"op":"set_party_join","chr":1,"can_join":false}"#),
            Ok(SaveEdit::SetPartyJoin { chr: 1, can_join: false })
        );
        assert_eq!(
            parse_edit(r#"{"op":"set_party_slot","chr":2,"slot":0}"#),
            Ok(SaveEdit::SetPartySlot { chr: 2, slot: 0 })
        );
        assert_eq!(
            parse_edit(r#"{"op":"set_chest_flag","id":"omeg00_center","opened":true}"#),
            Ok(SaveEdit::SetChestFlag { id: "omeg00_center".into(), opened: true })
        );
        assert_eq!(parse_edit(r#"{"op":"reset_omega_minigame"}"#), Ok(SaveEdit::ResetOmegaMinigame));
        assert!(parse_edit(r#"{"op":"set_party_join","chr":7,"can_join":true}"#).is_err());
        assert!(parse_edit(r#"{"op":"set_party_slot","chr":0,"slot":4}"#).is_err());
        assert!(parse_edit(r#"{"op":"set_chest_flag","id":"bogus","opened":true}"#).is_err());
        assert!(parse_edit(r#"{"op":"unknown"}"#).is_err());
    }

    /// Game-gated census test: parses `omeg0000.ebp` and `omeg0100.ebp` from the shipped archive and verifies that
    /// every `f002`/`f170` chest worker setting opened stand motion `0x50021002` is accounted for in `OMEGA_CHESTS`
    /// with the exact `save_offset`, `bit_mask`, and `takara` reward list, and verifies `v31` is `storage 6 + 0x94`.
    #[test]
    fn omega_chest_census_matches_shipped_scripts() {
        use ffx_script::opcode::by_name;
        use ffx_script::{Container, Instr, Script};

        let test = "save_editor::omega_chest_census_matches_shipped_scripts";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");

        let func = by_name("func").unwrap();
        let func_facc = by_name("func_facc").unwrap();
        let pushimm = by_name("pushimm").unwrap();
        let pushc = by_name("pushc").unwrap();
        let pushva = by_name("pushva").unwrap();
        let and_op = by_name("and").unwrap();
        let native_of = |i: &Instr| (i.opcode == func || i.opcode == func_facc).then_some(i.operand).flatten();
        let int_of = |s: &Script, w: usize, i: &Instr| -> Option<i32> {
            if i.opcode == pushimm {
                Some(i32::from(i.operand?.cast_signed()))
            } else if i.opcode == pushc {
                s.int_const(w, i.operand?)
            } else {
                None
            }
        };

        let mut seen_workers: Vec<(u16, u16, u32, u8, Vec<u16>)> = Vec::new();
        for (room_map, path) in [
            (OMEG00_MAP, "ffx_ps2/ffx/master/jppc/event/obj/om/omeg0000/omeg0000.ebp"),
            (OMEG01_MAP, "ffx_ps2/ffx/master/jppc/event/obj/om/omeg0100/omeg0100.ebp"),
        ] {
            let raw = importer.read(path).expect("read omeg ebp");
            let c = Container::parse(raw).expect("parse omeg ebp");
            let s = &c.script;
            if room_map == OMEG00_MAP {
                let (word, _) = s.variable(9, 31).expect("omeg0000 w9 v31");
                assert_eq!((word >> 25) & 0x7, 6, "v31 must be storage 6");
                assert_eq!(word & 0x00ff_ffff, OMEGA_MINIGAME_VAR_OFFSET, "v31 offset must be 0x94");
            }
            for (w_idx, w) in s.workers().iter().enumerate() {
                let Some(&e0) = w.entries.first() else { continue };
                let e0_end = w.entries.iter().copied().filter(|&e| e > e0).min().unwrap_or(w.range.end);
                let Ok(e0_code) = s.decode(e0..e0_end) else { continue };
                let is_chest_model = e0_code
                    .windows(2)
                    .any(|p| native_of(&p[1]) == Some(0x0001) && matches!(int_of(s, w_idx, &p[0]), Some(0x5002 | 0x50aa)));
                let sets_open_motion = e0_code
                    .windows(2)
                    .any(|p| native_of(&p[1]) == Some(0x5025) && int_of(s, w_idx, &p[0]) == Some(0x5002_1002));
                if !is_chest_model || !sets_open_motion {
                    continue;
                }
                let mut found_flag = None;
                for win in e0_code.windows(4) {
                    if win[1].opcode == pushva && win[3].opcode == and_op {
                        let Some(idx) = int_of(s, w_idx, &win[0]) else { continue };
                        let Some(mask) = int_of(s, w_idx, &win[2]) else { continue };
                        let Some(var_id) = win[1].operand else { continue };
                        let Some((word, _)) = s.variable(w_idx, var_id) else { continue };
                        let storage = (word >> 25) & 0x7;
                        let off = word & 0x00ff_ffff;
                        if storage == 0 {
                            found_flag = Some((0x1ec + off + idx as u32, mask as u8));
                            break;
                        }
                    }
                }
                let (save_off, mask) = found_flag.expect("chest e0 must test a storage-0 bit");
                let Ok(all_code) = s.decode(w.range.clone()) else { continue };
                let takara: Vec<u16> = all_code
                    .windows(2)
                    .filter(|p| native_of(&p[1]) == Some(0x015b))
                    .filter_map(|p| int_of(s, w_idx, &p[0]).map(|v| v as u16))
                    .collect();
                seen_workers.push((room_map, w_idx as u16, save_off, mask, takara));
            }
        }

        assert_eq!(seen_workers.len(), 15, "Omega Ruins must have 15 chest workers");
        let total_listed: usize = OMEGA_CHESTS.iter().map(|c| c.workers.len()).sum();
        assert_eq!(total_listed, seen_workers.len());
        for (map_id, w, save_off, mask, takara) in seen_workers {
            let entry = OMEGA_CHESTS
                .iter()
                .find(|c| c.map_id == map_id && c.workers.contains(&w))
                .unwrap_or_else(|| panic!("worker {w} in map {map_id} missing from OMEGA_CHESTS"));
            assert_eq!(entry.save_offset, save_off, "save_offset mismatch for {}", entry.id);
            assert_eq!(entry.bit_mask, mask, "bit_mask mismatch for {}", entry.id);
            assert_eq!(entry.takara, takara.as_slice(), "takara mismatch for {}", entry.id);
        }
    }

    #[test]
    fn ronso_rage_unlock_and_lock_write_only_the_single_named_bit() {
        let mut save = MemBackend::new(u32::from(OMEG00_MAP));
        // Sentinel bytes around g_SaveSharedCommands (0x3d6c..0x3d8c) and in Kimahri's ply_save[3]
        save.mem.write(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET, 0x55u8);
        save.mem.write(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 1, 0x03u8); // starting 0x3068, 0x3069 set
        save.mem.write(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 2, 0xa0u8); // high nibble unrelated commands
        save.mem.write(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 3, 0x77u8);
        let kimahri_before: Vec<u8> = (0..PLY_SAVE_SIZE).map(|o| save.mem.read::<u8>(ply(KIMAHRI_CHR) + o)).collect();

        // Check every non-starting Ronso Rage (0x306a..=0x3073) across both bytes (0x3d6d and 0x3d6e)
        for cmd in (RONSO_RAGE_FIRST + 2)..=RONSO_RAGE_LAST {
            let (off, mask) = ronso_rage_byte_bit(cmd).expect("valid rage");
            let addr = SAVE_DATA_BASE + off;
            let before_region: Vec<u8> = (0..16u32).map(|o| save.mem.read::<u8>(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + o)).collect();

            let res = apply_edit(&mut save, &SaveEdit::SetRonsoRage { cmd, unlocked: true }).expect("unlock rage");
            assert_eq!(res["unlocked_before"], false);
            assert_eq!(res["unlocked_after"], true);
            assert_eq!(res["changed"], true);
            assert_eq!(ffx_battle::save::bridge::ms_get_save_command(&mut save.mem, i32::from(KIMAHRI_CHR), u32::from(cmd)), 1);

            for (i, &b) in before_region.iter().enumerate() {
                let cur = save.mem.read::<u8>(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + i as u32);
                if SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + i as u32 == addr {
                    assert_eq!(cur, b | mask, "cmd 0x{cmd:04x} must set only bit 0x{mask:02x}");
                } else {
                    assert_eq!(cur, b, "cmd 0x{cmd:04x} modified unrelated shared command byte +{i}");
                }
            }

            let res2 = apply_edit(&mut save, &SaveEdit::SetRonsoRage { cmd, unlocked: false }).expect("lock rage");
            assert_eq!(res2["unlocked_before"], true);
            assert_eq!(res2["unlocked_after"], false);
            assert_eq!(res2["changed"], true);
            assert_eq!(ffx_battle::save::bridge::ms_get_save_command(&mut save.mem, i32::from(KIMAHRI_CHR), u32::from(cmd)), 0);
            for (i, &b) in before_region.iter().enumerate() {
                assert_eq!(save.mem.read::<u8>(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + i as u32), b);
            }
        }

        // Kimahri's ply_save[3] must be completely untouched
        let kimahri_after: Vec<u8> = (0..PLY_SAVE_SIZE).map(|o| save.mem.read::<u8>(ply(KIMAHRI_CHR) + o)).collect();
        assert_eq!(kimahri_before, kimahri_after, "ply_save[3] must not be modified by Ronso Rage edits");
    }

    #[test]
    fn ronso_rage_refuses_locking_starting_rages_and_invalid_ids() {
        assert!(parse_edit(r#"{"op":"set_ronso_rage","cmd":12391,"unlocked":true}"#).is_err()); // 0x3067
        assert!(parse_edit(r#"{"op":"set_ronso_rage","cmd":12404,"unlocked":true}"#).is_err()); // 0x3074
        assert!(parse_edit(r#"{"op":"set_ronso_rage","cmd":12392,"unlocked":"yes"}"#).is_err());
        assert_eq!(
            parse_edit(r#"{"op":"set_ronso_rage","cmd":12403,"unlocked":true}"#).unwrap(),
            SaveEdit::SetRonsoRage { cmd: 0x3073, unlocked: true }
        );

        let mut save = MemBackend::new(u32::from(OMEG00_MAP));
        // Locking either starting Rage (0x3068, 0x3069) is refused without modifying any byte
        save.mem.write(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 1, 0x03u8);
        for cmd in [RONSO_RAGE_FIRST, RONSO_RAGE_FIRST + 1] {
            let err = apply_edit(&mut save, &SaveEdit::SetRonsoRage { cmd, unlocked: false }).unwrap_err();
            assert!(err.contains("starting Ronso Rages cannot be locked"), "got: {err}");
        }
        assert_eq!(save.mem.read::<u8>(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 1), 0x03u8);

        // Unlocking a starting Rage (e.g. repairing a save that cleared it) is allowed
        save.mem.write(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 1, 0x00u8);
        let ok = apply_edit(&mut save, &SaveEdit::SetRonsoRage { cmd: RONSO_RAGE_FIRST, unlocked: true }).unwrap();
        assert_eq!(ok["unlocked_after"], true);
        assert_eq!(save.mem.read::<u8>(SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 1), 0x01u8);
    }

    #[test]
    fn ronso_rage_ids_match_shipped_status_rom() {
        let Some(dir) = crate::test_support::game_dir("save_editor::ronso_rage_ids_match_shipped_status_rom") else {
            return;
        };
        let importer = ffx_import::Importer::open(&dir).expect("open game archive");
        let bytes = importer
            .read("ffx_ps2/ffx/master/jppc/battle/kernel/st_number.bin")
            .expect("read st_number.bin");
        let table = ffx_kernel::Table::parse(&bytes).expect("parse st_number.bin");
        let mut ids = Vec::new();
        for id in table.ids() {
            if let Some(rec) = table.record(id)
                && rec.len() >= 4
                && rec[0] == KIMAHRI_CHR
                && rec[1] == 0
            {
                ids.push(u16::from_le_bytes([rec[2], rec[3]]));
            }
        }
        let expected: Vec<u16> = (RONSO_RAGE_FIRST..=RONSO_RAGE_LAST).collect();
        assert_eq!(ids, expected, "st_number.bin Kimahri Ronso Rages must be 0x3068..=0x3073");
    }
}
