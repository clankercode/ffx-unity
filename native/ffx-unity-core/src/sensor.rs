// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B48, sensor).

//! Sensor and Scan (Libra) battle HUD state, read from game memory at each
//! update's boundary (a snapshot observer, nothing written to the game).
//!
//! ## The game's rules (`upstream/ffx-rust`)
//!
//! - **Party Sensor (`MsMenuCheckLook`, `0x0078f9e0`, `ffx-battle/src/flow.rs`):**
//!   active when `MENU_LOOK` (`0x0112a915`) is nonzero, or any party/aeon actor
//!   `0..0x12` has Sensor (`+0x6bc` bit 0, `ABILITY_SEE` — from weapon auto-ability
//!   `0x8000` or innate on Valefor), is not KO'd (`+0xdcc == 0`), and can act
//!   (`MsAutoCommandStatusCheck(actor, 1, 1, 0) != 0`: in battle `+0xdc8`, not
//!   petrified, asleep, confused, berserk, or blown away).
//! - **Per-fiend Sensor visibility (`MsMenuCheckChrLook`, `0x0078f990`):**
//!   allowed when `MENU_LOOK != 0` or the actor is a monster (`0x14..=0x1b`)
//!   without the hidden-from-Sensor bit (`+0x5b8` bit 3, `STAT_SP_SEE_THROUGH`).
//! - **Per-fiend Scan flag (`MsMenuCheckChrLive`, `0x0078f970`):**
//!   bit 0 of `+0x616` (`STAT_LIVE`), set once Scan succeeds on that fiend.
//! - **Aiming info window (`TOBtlCtrlInfoWin` `0x00891480` / `TOBtlDrawInfoWin`
//!   `0x00893a30`):** shown while targeting (`kind == 1` at `g_BtlActionDepth`),
//!   `LIBRA_AUTO` (`0x0133d6e0`) is not 1, the target (`g_BtlTargetChr`
//!   `0x0133d1f4`) is a single monster (`0x14..=0x1b`; group targets use `0xff`),
//!   and either `(party_sensor && target_sensor_ok)` or `target_scanned`. Shows
//!   HP / Max HP (`+0x5d0` / `+0x594`, never MP), element affinities (`+0x5dd`
//!   weak, `+0x5da` absorb, `+0x5db` immune, `+0x5dc` halve; bits 0..3 fire, ice,
//!   lightning, water), and active status names (`TOBtlSetInfoWinParam`
//!   `0x00899fd0` -> `MsMenuGetText(1, id, 1)`).
//! - **Aiming help line (`TOBtlCtrlInfoWinMes` `0x00891580` / `TOBtlDrawInfoWinMes`
//!   `0x00895140`):** shown while targeting a single monster, `LIBRA_AUTO != 1`,
//!   battle help toggle (`MsGetSaveMenu() & 0x400`) is on, and either
//!   `party_sensor` or `target_scanned`. Shows `MsGetMenuChrInfo(target, 1)`.
//! - **Scan (Libra) window (`TOBtlDrawLibraWindow` `0x00895390` /
//!   `TOBtlDrawLibraLeft` / `TOBtlDrawLibraRight`):** open while `LIBRA_STATE`
//!   (`i16 0x0133f6a8`) is in `2..=6` and `LIBRA_AUTO != 1`, for actor
//!   `LIBRA_CHR` (`i16 0x0133f6aa`). Shows name, HP / Max HP, Strength (`+0x5a8`),
//!   Magic (`+0x5aa`), all four element rows, status immunities (`g_LibraLines`
//!   `0x0133f6b2[0..g_LibraLineCount]` -> `MsMenuGetText(1, id, 1)`), and full
//!   Scan description (`MsGetMenuChrInfo(chr, 2)`).
//! - **Overkill (`MsCalcCommand` `0x007892e0`, `AfterDamageProcess`
//!   `0x0078f060`, `MsDamageCheckDeath` `0x0078c740`; lane B319):** a fiend's
//!   threshold is its monster record's `overkill` word (kernel stat, record
//!   `+0x1c`; `ffx-kernel/src/schema.rs`), which `MsSetRamChr` (`0x0079b4f0`,
//!   `ffx-battle/src/save_param.rs`, `ram_monster_data`) copies into the actor's
//!   `+0x5a4` and into the overkill HP counter `+0xf60`. `MsCalcCommand`
//!   (`ffx-battle/src/stat.rs`) sets `+0xf60` back to `+0x5a4` for every target
//!   a command hits, right before that target's damage is calculated, and
//!   `after_damage_process` (`ffx-battle/src/after_damage.rs`) takes each HP
//!   damage figure of that action off it (its hits add up; the figure is the
//!   damage dealt, whatever HP was left). A fiend that dies rewarding the kill
//!   is an overkill when `+0xf60` is `<= 0` and `NO_OVERKILL` (`0x0112a914`: a
//!   battle flag, battle option `0xd1` of `ffx-menu/src/l8_mbs.rs`, reached by
//!   battle script calls) is 0. Because the comparison is `<= 0` (`threshold -
//!   dealt <= 0`, also in `dmg_calc` `ffx-battle/src/damage.rs`), dealing at
//!   least `threshold` (not `threshold + 1`) triggers an overkill. The counter
//!   is per action: between two actions it holds the last action's leftover,
//!   not what the next blow needs, which starts from the threshold again.
//!   Sensor and Scan show the threshold: the action that kills must deal at
//!   least that much HP damage in all. They read it (`+0x5a4`) only where they
//!   read the HP, and show nothing when `NO_OVERKILL` is set or the word is
//!   not positive (both pack 0).

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::actor::bridge::{
    CHR_TOP, ms_get_chr, ms_get_ram_chr_hp, ms_get_ram_chr_hp_max, ms_get_ram_chr_mag,
    ms_get_ram_chr_name,
};
use ffx_battle::death::bridge::NO_OVERKILL;
use ffx_battle::flow::bridge::{ms_menu_check_chr_look, ms_menu_check_look};
use ffx_battle::menu::bridge::{ms_get_chr_status_bits, ms_get_menu_chr_info, ms_menu_get_text};
use ffx_battle::minor::bridge::{
    ms_get_ram_chr_str, ms_menu_abs_element, ms_menu_bit_status, ms_menu_check_chr_live,
    ms_menu_count_status, ms_menu_half_element, ms_menu_inv_element, ms_menu_weak_element2,
};
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem;
use ffx_host::exec::Shared;
use ffx_system::msg;

use crate::battle::{ACTORS, FIRST_MONSTER, Overlay, Source};

/// The command window's level (`g_BtlActionDepth`, `i8`: -1 none) and level
/// records (`0x0133c950`, 0xf0 bytes; `+2` kind byte, 1 = target pick).
const BTL_ACTION_DEPTH: u32 = 0x023c_c092;
const BTL_LEVEL_KIND: u32 = 0x0133_c952;
const BTL_LEVEL: u32 = 0xf0;
/// `g_BtlTargetChr` (`u16` at `0x0133d1f4`): single target index, `0xff` for
/// whole-side or none.
const TARGET_CHR: u32 = 0x0133_d1f4;
/// Auto-battle / hidden battle UI (`0x0133d6e0`, `i32` == 1 hides info/Scan).
const LIBRA_AUTO: u32 = 0x0133_d6e0;
/// `g_SaveMenu` (`0x0113079c`, `u32`): bit `0x400` is the battle help toggle.
const SAVE_MENU: u32 = 0x0113_079c;
const HELP_TOGGLE: u32 = 0x400;
/// Scan (Libra) popup window state (`i16 0x0133f6a8`: 2 opening, 3..=6 open),
/// target (`i16 0x0133f6aa`), line count (`i16 0x0133f6b0`), line IDs
/// (`u16[]` from `0x0133f6b2`).
const LIBRA_STATE: u32 = 0x0133_f6a8;
const LIBRA_CHR: u32 = 0x0133_f6aa;
const LIBRA_LINE_COUNT: u32 = 0x0133_f6b0;
const LIBRA_LINES: u32 = 0x0133_f6b2;
/// Actor `+0x5a4`: the overkill threshold (a monster's kernel `overkill` word).
const CHR_OVERKILL: u32 = 0x5a4;

/// Number of monster actor slots (`0x14..=0x1b`).
const MONSTERS: u32 = 8;
/// Cap on raw FFX bytes read per help text / name / status label.
const MAX_HELP_BYTES: u32 = 512;
const MAX_NAME_BYTES: u32 = 40;
const MAX_STATUS_BYTES: u32 = 64;
const MAX_STATUSES: usize = 40;

/// Binary header magic, version, and byte length (`native/include/ffx_unity_battle.h`).
/// The header was 52 bytes until lane B319 grew it at its end (two overkill
/// words and a second flags byte); the version stays 1 because the length is
/// in the header and the payload follows it.
pub const MAGIC: u32 = u32::from_le_bytes(*b"FXSN");
pub const VERSION: u16 = 1;
pub const HEADER: usize = 61;

/// Flag bits in header byte 12.
pub const FLAG_IN_BATTLE: u8 = 1 << 0;
pub const FLAG_PARTY_SENSOR: u8 = 1 << 1;
pub const FLAG_SHOW_INFO: u8 = 1 << 2;
pub const FLAG_SHOW_HELP: u8 = 1 << 3;
pub const FLAG_TARGET_SCANNED: u8 = 1 << 4;
pub const FLAG_TARGET_HIDDEN: u8 = 1 << 5;
pub const FLAG_SCAN_OPEN: u8 = 1 << 6;
pub const FLAG_HELP_ENABLED: u8 = 1 << 7;

/// Flag bits in header byte 60 (lane B319).
/// The battle allows no overkill (`NO_OVERKILL` set): every threshold packs 0.
pub const FLAG_NO_OVERKILL: u8 = 1 << 0;

/// Elemental affinity masks (low 4 bits: bit 0 Fire, 1 Ice, 2 Lightning, 3 Water).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Elements {
    pub weak: u8,
    pub absorb: u8,
    pub immune: u8,
    pub half: u8,
}

/// One update's Sensor and Scan state.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct State {
    pub update: u32,
    pub in_battle: bool,
    pub party_sensor: bool,
    pub show_info: bool,
    pub show_help: bool,
    pub target_scanned: bool,
    pub target_hidden: bool,
    pub help_enabled: bool,
    /// The battle allows no overkill (`NO_OVERKILL` set; lane B319): then both
    /// thresholds below are 0 whatever the actors hold.
    pub no_overkill: bool,
    /// Targeted monster index (`0x14..=0x1b`), or `0xff` when not aiming at a
    /// single monster.
    pub target_actor: u8,
    pub target_hp: i32,
    pub target_max_hp: i32,
    /// Overkill threshold of the targeted monster (`+0x5a4`; lane B319): the
    /// HP damage the action that kills it must deal in all. 0 when hidden, the
    /// threshold is not positive, or the battle has no overkills.
    pub target_overkill: i32,
    pub target_elements: Elements,
    /// Raw FFX-encoded bytes of `MsGetMenuChrInfo(target, 1)` when `show_help`.
    pub target_help: Vec<u8>,
    /// Raw FFX-encoded status names (`MsMenuGetText(1, id, 1)`) when `show_info`.
    pub target_statuses: Vec<Vec<u8>>,
    /// Scan popup window (`TOBtlDrawLibraWindow`).
    pub scan_open: bool,
    pub scan_actor: u8,
    pub scan_state: i16,
    pub scan_hp: i32,
    pub scan_max_hp: i32,
    pub scan_str: u8,
    pub scan_mag: u8,
    /// Overkill threshold of the scanned monster (`+0x5a4`; lane B319), as
    /// [`State::target_overkill`]; 0 for a party member or when there is none.
    pub scan_overkill: i32,
    pub scan_elements: Elements,
    pub scan_name: Vec<u8>,
    pub scan_help: Vec<u8>,
    pub scan_immunities: Vec<Vec<u8>>,
}

impl Default for State {
    fn default() -> Self {
        Self {
            update: 0,
            in_battle: false,
            party_sensor: false,
            show_info: false,
            show_help: false,
            target_scanned: false,
            target_hidden: false,
            help_enabled: false,
            no_overkill: false,
            target_actor: 0xff,
            target_hp: 0,
            target_max_hp: 0,
            target_overkill: 0,
            target_elements: Elements::default(),
            target_help: Vec::new(),
            target_statuses: Vec::new(),
            scan_open: false,
            scan_actor: 0xff,
            scan_state: 0,
            scan_hp: 0,
            scan_max_hp: 0,
            scan_str: 0,
            scan_mag: 0,
            scan_overkill: 0,
            scan_elements: Elements::default(),
            scan_name: Vec::new(),
            scan_help: Vec::new(),
            scan_immunities: Vec::new(),
        }
    }
}

/// Reads a NUL-terminated FFX text sequence at `addr`, respecting multi-byte
/// control codes via `ffx_system::msg::skip_code`, up to `limit` bytes.
fn read_ffx_text(mem: &impl Mem, addr: u32, limit: u32) -> Vec<u8> {
    if addr == 0 {
        return Vec::new();
    }
    let mut out = Vec::new();
    let mut offset = 0u32;
    while offset < limit {
        let len = msg::skip_code(|j| {
            let at = offset.saturating_add(j);
            if at < limit {
                mem.read::<u8>(addr.wrapping_add(at))
            } else {
                0
            }
        });
        if len == 0 || len > limit - offset {
            break;
        }
        for i in 0..len {
            out.push(mem.read::<u8>(addr.wrapping_add(offset + i)));
        }
        offset += len;
    }
    out
}

fn read_elements(mem: &impl Mem, chr: u32) -> Elements {
    Elements {
        weak: (ms_menu_weak_element2(mem, chr) & 0x0f) as u8,
        absorb: (ms_menu_abs_element(mem, chr) & 0x0f) as u8,
        immune: (ms_menu_inv_element(mem, chr) & 0x0f) as u8,
        half: (ms_menu_half_element(mem, chr) & 0x0f) as u8,
    }
}

fn push_menu_text(mem: &impl Mem, id: u32, out: &mut Vec<Vec<u8>>) {
    if out.len() >= MAX_STATUSES {
        return;
    }
    let addr = ms_menu_get_text(mem, 1, id, 1);
    let bytes = read_ffx_text(mem, addr, MAX_STATUS_BYTES);
    if !bytes.is_empty() {
        out.push(bytes);
    }
}

/// Active status names for `chr` as `TOBtlSetInfoWinParam` (`0x00899fd0`)
/// collects them.
pub(crate) fn read_active_statuses(mem: &impl Mem, chr: u32) -> Vec<Vec<u8>> {
    let mut out = Vec::new();
    let bits = ms_get_chr_status_bits(mem, chr) & 0xffff;
    for i in 0..12u32 {
        if (bits >> i) & 1 != 0 {
            push_menu_text(mem, 0x1006 + i, &mut out);
        }
    }
    let counts = ms_menu_count_status(mem, chr);
    if counts != 0 {
        for i in 0..13u32 {
            if mem.read::<u8>(counts.wrapping_add(i)) != 0 {
                push_menu_text(mem, 0x1012 + i, &mut out);
            }
        }
    }
    let extra = ms_menu_bit_status(mem, chr) & 0xffff;
    for i in 0..15u32 {
        if (extra >> i) & 1 != 0 {
            push_menu_text(mem, 0x1020 + i, &mut out);
        }
    }
    out
}

/// Status immunity / trait lines from `g_LibraLines` (`0x0133f6b0` /
/// `0x0133f6b2`), as `TOBtlDrawLibraLeft` cycles through them.
fn read_scan_immunities(mem: &impl Mem) -> Vec<Vec<u8>> {
    let count = usize::try_from(mem.read::<i16>(LIBRA_LINE_COUNT).max(0))
        .unwrap_or(0)
        .min(MAX_STATUSES);
    let mut out = Vec::with_capacity(count);
    for k in 0..count {
        #[allow(clippy::cast_possible_truncation)] // clamped to MAX_STATUSES
        let id = u32::from(mem.read::<u16>(LIBRA_LINES.wrapping_add(2 * k as u32)));
        push_menu_text(mem, id, &mut out);
    }
    out
}

/// True when the battle command window at `g_BtlActionDepth` is in target-pick
/// mode (`TOBtlCtrlInfoWin`'s `command_window_open`).
fn is_targeting(mem: &impl Mem) -> bool {
    let depth = mem.read::<i8>(BTL_ACTION_DEPTH);
    if depth < 0 {
        return false;
    }
    let at = BTL_LEVEL_KIND.wrapping_add(u32::from(depth.min(7).cast_unsigned()) * BTL_LEVEL);
    mem.read::<u8>(at) == 1
}

/// Whether `actor` is one of the monster slots (`0x14..=0x1b`).
fn is_monster(actor: u32) -> bool {
    (FIRST_MONSTER..FIRST_MONSTER + MONSTERS).contains(&actor)
}

/// The overkill threshold Sensor and Scan show for the monster `chr`: its
/// `+0x5a4` when the battle allows overkills and it is positive; 0 when there
/// is no line to show.
fn read_overkill(mem: &impl Mem, chr: u32, no_overkill: bool) -> i32 {
    if no_overkill {
        return 0;
    }
    let threshold = mem.read::<i32>(ms_get_chr(mem, chr).wrapping_add(CHR_OVERKILL));
    if threshold > 0 { threshold } else { 0 }
}

static ALWAYS_SENSOR: AtomicBool = AtomicBool::new(false);

/// Enables or disables always-on Sensor (display-only, default false).
pub fn set_always_sensor(on: bool) {
    ALWAYS_SENSOR.store(on, Ordering::Release);
}

/// Whether always-on Sensor is currently enabled.
#[must_use]
pub fn always_sensor() -> bool {
    ALWAYS_SENSOR.load(Ordering::Acquire)
}

/// Reads the Sensor and Scan state of `update` from game memory using the
/// current `always_sensor()` setting (nothing written to the game).
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> State {
    read_with_always_sensor(source, update, always_sensor())
}

/// Reads the Sensor and Scan state of `update` from game memory (nothing
/// written to the game). When `always` is true, behaves as if a party member
/// with Sensor is active while keeping every other game rule intact (fiends
/// hidden from Sensor stay hidden until scanned; group targets, `LIBRA_AUTO`,
/// the help toggle and Scan are unchanged).
#[must_use]
pub fn read_with_always_sensor<S: Source>(source: &S, update: u32, always: bool) -> State {
    let mut mem = Overlay::new(source);
    let mut st = State {
        update,
        ..State::default()
    };
    if STATUS.get(&mem) == 0 || CHR_TOP.get(&mem) == 0 {
        return st;
    }
    st.in_battle = true;
    st.no_overkill = NO_OVERKILL.get(&mem) != 0;
    let libra_auto = mem.read::<i32>(LIBRA_AUTO) == 1;
    st.help_enabled = (mem.read::<u32>(SAVE_MENU) & HELP_TOGGLE) != 0;
    st.party_sensor = always || ms_menu_check_look(&mem) == -1;

    // Aiming at a single monster (`TOBtlCtrlInfoWin` + `TOBtlCtrlInfoWinMes`).
    if !libra_auto && is_targeting(&mem) {
        let target = u32::from(mem.read::<u16>(TARGET_CHR));
        if is_monster(target) {
            st.target_actor = target.to_le_bytes()[0];
            let chr_look = ms_menu_check_chr_look(&mem, target) == 1;
            let scanned = ms_menu_check_chr_live(&mem, target) == 1;
            st.target_scanned = scanned;
            st.target_hidden = !chr_look;
            st.show_info = (st.party_sensor && chr_look) || scanned;
            st.show_help = st.help_enabled && (st.party_sensor || scanned);

            if st.show_info {
                st.target_hp = ms_get_ram_chr_hp(&mem, target).cast_signed();
                st.target_max_hp = ms_get_ram_chr_hp_max(&mem, target).cast_signed();
                st.target_overkill = read_overkill(&mem, target, st.no_overkill);
                st.target_elements = read_elements(&mem, target);
                st.target_statuses = read_active_statuses(&mem, target);
            }
            if st.show_help {
                let addr = ms_get_menu_chr_info(&mut mem, target, 1);
                st.target_help = read_ffx_text(&mem, addr, MAX_HELP_BYTES);
            }
        }
    }

    // Scan (Libra) popup window (`TOBtlDrawLibraWindow`).
    let scan_state = mem.read::<i16>(LIBRA_STATE);
    let scan_chr = mem.read::<i16>(LIBRA_CHR);
    if !libra_auto
        && (2..=6).contains(&scan_state)
        && (0..ACTORS.cast_signed()).contains(&i32::from(scan_chr))
    {
        let chr = i32::from(scan_chr).cast_unsigned();
        st.scan_open = true;
        st.scan_actor = chr.to_le_bytes()[0];
        st.scan_state = scan_state;
        st.scan_hp = ms_get_ram_chr_hp(&mem, chr).cast_signed();
        st.scan_max_hp = ms_get_ram_chr_hp_max(&mem, chr).cast_signed();
        st.scan_str = ms_get_ram_chr_str(&mem, chr).min(255) as u8;
        st.scan_mag = ms_get_ram_chr_mag(&mem, chr).min(255) as u8;
        st.scan_overkill = if is_monster(chr) {
            read_overkill(&mem, chr, st.no_overkill)
        } else {
            0
        };
        st.scan_elements = read_elements(&mem, chr);
        let name_addr = ms_get_ram_chr_name(&mem, chr);
        st.scan_name = read_ffx_text(&mem, name_addr, MAX_NAME_BYTES);
        let help_addr = ms_get_menu_chr_info(&mut mem, chr, 2);
        st.scan_help = read_ffx_text(&mem, help_addr, MAX_HELP_BYTES);
        st.scan_immunities = read_scan_immunities(&mem);
    }

    st
}

/// Encodes `s` into the `"FXSN"` binary wire format
/// (`native/include/ffx_unity_battle.h`).
#[must_use]
pub fn encode(s: &State) -> Vec<u8> {
    let bit = |on: bool, mask: u8| if on { mask } else { 0 };
    let flags = bit(s.in_battle, FLAG_IN_BATTLE)
        | bit(s.party_sensor, FLAG_PARTY_SENSOR)
        | bit(s.show_info, FLAG_SHOW_INFO)
        | bit(s.show_help, FLAG_SHOW_HELP)
        | bit(s.target_scanned, FLAG_TARGET_SCANNED)
        | bit(s.target_hidden, FLAG_TARGET_HIDDEN)
        | bit(s.scan_open, FLAG_SCAN_OPEN)
        | bit(s.help_enabled, FLAG_HELP_ENABLED);

    let target_help_len = s.target_help.len().min(u16::MAX as usize);
    let target_status_count = s.target_statuses.len().min(u8::MAX as usize);
    let scan_name_len = s.scan_name.len().min(u8::MAX as usize);
    let scan_help_len = s.scan_help.len().min(u16::MAX as usize);
    let scan_immunity_count = s.scan_immunities.len().min(u8::MAX as usize);

    let mut b = Vec::with_capacity(
        HEADER + target_help_len + scan_name_len + scan_help_len + 16 * (target_status_count + scan_immunity_count),
    );
    b.extend(MAGIC.to_le_bytes());
    b.extend(VERSION.to_le_bytes());
    b.extend((HEADER as u16).to_le_bytes());
    b.extend(s.update.to_le_bytes());
    b.push(flags);
    b.push(s.target_actor);
    b.push(s.target_elements.weak);
    b.push(s.target_elements.absorb);
    b.push(s.target_elements.immune);
    b.push(s.target_elements.half);
    #[allow(clippy::cast_possible_truncation)] // clamped above
    b.extend((target_help_len as u16).to_le_bytes());
    b.extend(s.target_hp.to_le_bytes());
    b.extend(s.target_max_hp.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // clamped above
    b.push(target_status_count as u8);
    b.push(s.scan_actor);
    b.extend(s.scan_state.to_le_bytes());
    b.extend(s.scan_hp.to_le_bytes());
    b.extend(s.scan_max_hp.to_le_bytes());
    b.push(s.scan_str);
    b.push(s.scan_mag);
    b.push(s.scan_elements.weak);
    b.push(s.scan_elements.absorb);
    b.push(s.scan_elements.immune);
    b.push(s.scan_elements.half);
    #[allow(clippy::cast_possible_truncation)] // clamped above
    b.push(scan_name_len as u8);
    #[allow(clippy::cast_possible_truncation)] // clamped above
    b.push(scan_immunity_count as u8);
    #[allow(clippy::cast_possible_truncation)] // clamped above
    b.extend((scan_help_len as u16).to_le_bytes());
    b.extend([0u8; 2]);
    // lane B319: the header grew from 52 to 61 bytes, at its end (two overkill words, then a second
    // flags byte). The version stays 1: a reader that honours the header length finds the payload after
    // these.
    b.extend(s.target_overkill.to_le_bytes());
    b.extend(s.scan_overkill.to_le_bytes());
    b.push(bit(s.no_overkill, FLAG_NO_OVERKILL));
    debug_assert_eq!(b.len(), HEADER);

    b.extend_from_slice(&s.target_help[..target_help_len]);
    for item in s.target_statuses.iter().take(target_status_count) {
        let n = item.len().min(u8::MAX as usize);
        #[allow(clippy::cast_possible_truncation)]
        b.push(n as u8);
        b.extend_from_slice(&item[..n]);
    }
    b.extend_from_slice(&s.scan_name[..scan_name_len]);
    b.extend_from_slice(&s.scan_help[..scan_help_len]);
    for item in s.scan_immunities.iter().take(scan_immunity_count) {
        let n = item.len().min(u8::MAX as usize);
        #[allow(clippy::cast_possible_truncation)]
        b.push(n as u8);
        b.extend_from_slice(&item[..n]);
    }
    b
}

fn newest() -> &'static Mutex<Arc<State>> {
    static S: OnceLock<Mutex<Arc<State>>> = OnceLock::new();
    S.get_or_init(Mutex::default)
}

/// The newest update's Sensor and Scan state (empty before the first update).
#[must_use]
pub fn state() -> Arc<State> {
    Arc::clone(&newest().lock().unwrap_or_else(PoisonError::into_inner))
}

/// Registers the observer that reads each update's Sensor/Scan state on the
/// game thread (called before `snapshots::observe`).
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Shared> = Arc::downgrade(shared);
    shared.observers.add(Arc::new(move |snap| {
        let Some(shared) = weak.upgrade() else { return };
        let arena = Arc::clone(shared.arena());
        let update = snap.update;
        let next = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read(&arena, update)
        }))
        .unwrap_or_else(|_| State {
            update,
            ..State::default()
        });
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = Arc::new(next);
    }));
}

/// Test-only: serialises the tests of this binary that set or read the global
/// `ALWAYS_SENSOR`: the `sensor::tests` that set it, and
/// `abi::core::tests::c_header_calls_the_library`, whose C smoke (`smoke.c`)
/// toggles it, in parallel with the other unit tests. Hold the guard for the
/// whole test.
#[cfg(test)]
pub(crate) fn always_sensor_test_lock() -> std::sync::MutexGuard<'static, ()> {
    ALWAYS_SENSOR_TEST_LOCK
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

#[cfg(test)]
static ALWAYS_SENSOR_TEST_LOCK: Mutex<()> = Mutex::new(());

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;
    use std::sync::MutexGuard;

    /// Deterministic default-Off reader for unit tests so parallel tests never
    /// race with `smoke.c` toggling the global `ALWAYS_SENSOR` atomic.
    fn read(source: &Fake, update: u32) -> State {
        super::read_with_always_sensor(source, update, false)
    }

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at.wrapping_add(i), *b);
            }
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn i32(&self, at: u32, v: i32) {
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
    const SIZE: u32 = 0xf90;
    const MENU_TEXT_BLOCK: u32 = 0x2000_0000;

    fn actor(i: u32) -> u32 {
        TOP + i * SIZE
    }

    /// Minimal battle with Valefor (slot 8, innate Sensor), Tidus (slot 0, no
    /// Sensor), and Garuda (slot 20, HP 1400/1800, weak to Fire/Ice, Sensor
    /// help at `+0x90`, Scan help at `+0x190`).
    fn battle_fixture(with_sensor: bool) -> Fake {
        let m = Fake::default();
        // in battle + actor table
        m.put(0x0112_a8e0, &[1]);
        m.u32(0x0113_34d4, TOP);
        // help toggle enabled (0x400)
        m.u32(SAVE_MENU, HELP_TOGGLE);
        // targeting at depth 1 on monster 20
        m.put(BTL_ACTION_DEPTH, &[1]);
        m.put(BTL_LEVEL_KIND + BTL_LEVEL, &[1]);
        m.u16(TARGET_CHR, 20);

        // Party member 0 (Tidus): in battle, alive, no Sensor
        m.put(actor(0) + 0xdc8, &[1]);

        // Aeon 8 (Valefor): in battle when with_sensor, Sensor bit (+0x6bc & 1)
        if with_sensor {
            m.put(actor(8) + 0xdc8, &[1]);
            m.u16(actor(8) + 0x6bc, 1);
        }

        // Monster 20 (Garuda)
        let mon = actor(20);
        m.put(mon + 0xdc8, &[1]);
        m.i32(mon + 0x5d0, 1400);
        m.i32(mon + 0x594, 1800);
        m.put(mon + 0x5a8, &[18]); // Strength
        m.put(mon + 0x5aa, &[12]); // Magic
        m.put(mon + 0x5dd, &[0x03]); // Weak: Fire (1) + Ice (2)
        m.put(mon + 0x5da, &[0x04]); // Absorb: Lightning (4)
        m.put(mon + 0x5db, &[0x08]); // Immune: Water (8)
        m.put(mon + 0x5dc, &[0x00]); // Half: none
        m.put(mon + 0x540, &[0x56, 0x70, 0x81, 0x00]); // raw name bytes
        m.put(mon + 0xf74, &[0xff, 0xff]); // use embedded +0x90 / +0x190
        m.put(mon + 0x90, &[0x61, 0x62, 0x63, 0x00]); // Sensor help
        m.put(mon + 0x190, &[0x71, 0x72, 0x73, 0x74, 0x00]); // Scan help

        // Minimal menu text table row 1 (g_BtlMenuText at 0x011333f0, row 1 at +12)
        m.u32(0x0113_33f0 + 12 + 8, MENU_TEXT_BLOCK);
        // Excel header: 1 segment, ids 0..=0x30, stride 8, strings offset 0x188 (0x31 * 8) from data, data at +0x20
        m.u16(MENU_TEXT_BLOCK, 1);
        m.put(
            MENU_TEXT_BLOCK + 8,
            &[0, 0, 0x30, 0, 8, 0, 0x88, 0x01, 0x20, 0, 0, 0],
        );
        // Record 0x09 (id 0x1009 = Poison): second name offset at +4 -> 0x300
        let rec_poison = MENU_TEXT_BLOCK + 0x20 + 0x09 * 8;
        m.u16(rec_poison + 4, 0x300);
        // Record 0x1e (id 0x101e = Haste): second name offset at +4 -> 0x310
        let rec_haste = MENU_TEXT_BLOCK + 0x20 + 0x1e * 8;
        m.u16(rec_haste + 4, 0x310);
        // Strings base is MENU_TEXT_BLOCK + 0x20 + 0x31 * 8 = +0x1a8
        let strings = MENU_TEXT_BLOCK + 0x20 + 0x31 * 8;
        m.put(strings + 0x300, &[0x50, 0x51, 0x00]);
        m.put(strings + 0x310, &[0x52, 0x53, 0x54, 0x00]);
        m
    }

    #[test]
    fn without_sensor_nothing_is_revealed() {
        let m = battle_fixture(false);
        let before = m.0.borrow().clone();
        let st = read(&m, 10);
        assert!(st.in_battle);
        assert!(!st.party_sensor);
        assert!(!st.show_info);
        assert!(!st.show_help);
        assert_eq!(st.target_actor, 20);
        assert_eq!((st.target_hp, st.target_max_hp), (0, 0), "hidden HP never leaked");
        assert_eq!(st.target_elements, Elements::default());
        assert!(st.target_help.is_empty());
        assert!(st.target_statuses.is_empty());
        assert_eq!(*m.0.borrow(), before, "read must not mutate game memory");
    }

    #[test]
    fn with_sensor_reveals_hp_elements_statuses_and_help() {
        let m = battle_fixture(true);
        // Poison (+0x606 bit 3 -> id 0x1009) and Haste (+0x608 + 11 -> id 0x101d? wait: counter 11 is 0x1012+11=0x101d, counter 12 is 0x101e)
        m.u16(actor(20) + 0x606, 1 << 3);
        m.put(actor(20) + 0x608 + 12, &[1]); // slow counter 12 -> 0x101e
        let st = read(&m, 11);
        assert!(st.party_sensor);
        assert!(st.show_info);
        assert!(st.show_help);
        assert!(!st.target_scanned);
        assert!(!st.target_hidden);
        assert_eq!((st.target_hp, st.target_max_hp), (1400, 1800));
        assert_eq!(
            st.target_elements,
            Elements {
                weak: 0x03,
                absorb: 0x04,
                immune: 0x08,
                half: 0x00,
            }
        );
        assert_eq!(st.target_help, vec![0x61, 0x62, 0x63]);
        assert_eq!(
            st.target_statuses,
            vec![vec![0x50, 0x51], vec![0x52, 0x53, 0x54]]
        );
    }

    #[test]
    fn ko_or_incapacitated_sensor_holder_disables_sensor() {
        let m = battle_fixture(true);
        // Valefor KO'd (+0xdcc = 1)
        m.put(actor(8) + 0xdcc, &[1]);
        let st = read(&m, 12);
        assert!(!st.party_sensor);
        assert!(!st.show_info);
        assert!(!st.show_help);

        // Alive again, but petrified (+0xdce = 1)
        m.put(actor(8) + 0xdcc, &[0]);
        m.put(actor(8) + 0xdce, &[1]);
        let st = read(&m, 13);
        assert!(!st.party_sensor);
        assert!(!st.show_info);
    }

    #[test]
    fn fiend_hidden_from_sensor_hides_hp_until_scanned() {
        let m = battle_fixture(true);
        // +0x5b8 bit 3 (STAT_SP_SEE_THROUGH): hidden from Sensor
        m.u16(actor(20) + 0x5b8, 1 << 3);
        let st = read(&m, 14);
        assert!(st.party_sensor);
        assert!(st.target_hidden);
        assert!(!st.show_info, "HP and elements stay hidden");
        assert_eq!((st.target_hp, st.target_max_hp), (0, 0));
        assert!(st.show_help, "TOBtlCtrlInfoWinMes still shows hint if present");

        // Once Scan sets +0x616 bit 0 (STAT_LIVE), info shows even without Sensor
        m.put(actor(8) + 0xdc8, &[0]); // remove Sensor holder
        m.u16(actor(20) + 0x616, 1);
        let st = read(&m, 15);
        assert!(!st.party_sensor);
        assert!(st.target_scanned);
        assert!(st.show_info);
        assert!(st.show_help);
        assert_eq!((st.target_hp, st.target_max_hp), (1400, 1800));
    }

    #[test]
    fn group_target_and_help_toggle_and_libra_auto_are_respected() {
        let m = battle_fixture(true);
        // Whole-side target sets TARGET_CHR = 0xff
        m.u16(TARGET_CHR, 0xff);
        let st = read(&m, 16);
        assert!(!st.show_info && !st.show_help);
        assert_eq!(st.target_actor, 0xff);

        // Single target, help toggle off -> HP shows, help hidden
        m.u16(TARGET_CHR, 20);
        m.u32(SAVE_MENU, 0);
        let st = read(&m, 17);
        assert!(st.show_info && !st.show_help && !st.help_enabled);
        assert!(st.target_help.is_empty());

        // LIBRA_AUTO == 1 hides everything
        m.u32(SAVE_MENU, HELP_TOGGLE);
        m.i32(LIBRA_AUTO, 1);
        let st = read(&m, 18);
        assert!(!st.show_info && !st.show_help);
    }

    /// `MENU_LOOK` (`0x0112a915`) turns on Sensor for the party and makes
    /// every fiend lookable, even one hidden from Sensor (`+0x5b8` bit 3).
    #[test]
    fn menu_look_forces_sensor_and_overrides_the_hidden_bit() {
        let m = battle_fixture(false);
        m.u16(actor(20) + 0x5b8, 1 << 3);
        m.put(0x0112_a915, &[1]);
        let st = read(&m, 30);
        assert!(st.party_sensor);
        assert!(!st.target_hidden);
        assert!(st.show_info);
        assert_eq!((st.target_hp, st.target_max_hp), (1400, 1800));
    }

    /// The overkill threshold (`+0x5a4`) follows the HP's rule: read only when
    /// Sensor or a Scan reveals the fiend, so it stays 0 (no line) without.
    #[test]
    fn overkill_threshold_reads_with_the_hp_and_stays_hidden_without_sensor() {
        let m = battle_fixture(false);
        m.i32(actor(20) + 0x5a4, 1234);
        let hidden = read(&m, 90);
        assert!(!hidden.show_info);
        assert_eq!(hidden.target_overkill, 0, "no Sensor: the threshold never leaked");
        // Scan reveals it without Sensor
        m.u16(actor(20) + 0x616, 1);
        let scanned = read(&m, 91);
        assert!(scanned.show_info);
        assert_eq!((scanned.target_hp, scanned.target_max_hp, scanned.target_overkill), (1400, 1800, 1234));
        m.u16(actor(20) + 0x616, 0);

        // With Sensor, unless the fiend is hidden from Sensor
        m.put(actor(8) + 0xdc8, &[1]);
        m.u16(actor(8) + 0x6bc, 1);
        m.u16(actor(20) + 0x5b8, 1 << 3);
        let veiled = read(&m, 92);
        assert!(veiled.party_sensor && veiled.target_hidden && !veiled.show_info);
        assert_eq!(veiled.target_overkill, 0, "hidden from Sensor: no threshold either");
        m.u16(actor(20) + 0x5b8, 0);
        let shown = read(&m, 93);
        assert_eq!(shown.target_overkill, 1234);

        // What hides the HP hides the threshold: a group target, a party aim, auto-battle, no target pick.
        m.u16(TARGET_CHR, 0xff);
        assert_eq!(read(&m, 94).target_overkill, 0, "group target");
        m.i32(actor(0) + 0x5a4, 777);
        m.i32(actor(8) + 0x5a4, 888);
        for party in [0u16, 8, 0x13] {
            m.u16(TARGET_CHR, party);
            let st = read(&m, 94);
            assert!(!st.show_info, "party aim {party} shows no info");
            assert_eq!(st.target_overkill, 0, "party aim {party} never leaks +0x5a4");
        }
        m.u16(TARGET_CHR, 20);
        m.i32(LIBRA_AUTO, 1);
        assert_eq!(read(&m, 95).target_overkill, 0, "auto-battle");
        m.i32(LIBRA_AUTO, 0);
        m.put(BTL_LEVEL_KIND + BTL_LEVEL, &[2]);
        assert_eq!(read(&m, 96).target_overkill, 0, "not a target pick");
        m.put(BTL_LEVEL_KIND + BTL_LEVEL, &[1]);
        let before = m.0.borrow().clone();
        assert_eq!(read(&m, 97).target_overkill, 1234);
        assert_eq!(*m.0.borrow(), before, "read must not mutate game memory");
    }

    /// No line when the battle has no overkills (`NO_OVERKILL` nonzero) or the
    /// threshold is not positive; a positive one is read as it is.
    #[test]
    fn overkill_threshold_is_none_for_no_overkill_or_a_non_positive_threshold() {
        let m = battle_fixture(true);
        for (threshold, shown) in [(0, 0), (-5, 0), (1, 1), (1234, 1234), (99_999, 99_999)] {
            m.i32(actor(20) + 0x5a4, threshold);
            assert_eq!(read(&m, 98).target_overkill, shown, "threshold {threshold}");
        }
        m.i32(actor(20) + 0x5a4, 1234);
        for flag in [1u8, 2, 255] {
            m.put(0x0112_a914, &[flag]);
            let st = read(&m, 99);
            assert_eq!(st.target_overkill, 0, "NO_OVERKILL {flag}: HP still shows");
            assert!(st.show_info);
            assert!(st.no_overkill, "NO_OVERKILL {flag} is reported as such");
        }
        m.put(0x0112_a914, &[0]);
        let st = read(&m, 100);
        assert_eq!(st.target_overkill, 1234, "NO_OVERKILL cleared");
        assert!(!st.no_overkill);
        let wire = encode(&st);
        assert_eq!(wire[60], 0, "no overkill flag on the wire");
    }

    /// The Scan popup reads the scanned monster's threshold; a party member
    /// has no overkill (its `+0x5a4` is another stat), and `NO_OVERKILL` hides
    /// it there too.
    #[test]
    fn scan_popup_reads_the_overkill_threshold_of_a_monster_only() {
        let m = battle_fixture(false);
        m.i32(actor(20) + 0x5a4, 1234);
        m.i32(actor(0) + 0x5a4, 777);
        m.u16(LIBRA_STATE, 4);
        m.u16(LIBRA_CHR, 20);
        let st = read(&m, 101);
        assert!(st.scan_open);
        assert_eq!(st.scan_overkill, 1234);
        assert_eq!(st.target_overkill, 0, "the aim shows nothing without Sensor");

        m.u16(LIBRA_CHR, 0);
        assert_eq!(read(&m, 102).scan_overkill, 0, "a party member has no overkill threshold");
        m.u16(LIBRA_CHR, 0x1b);
        assert_eq!(read(&m, 103).scan_overkill, 0, "a monster slot with no threshold");

        m.put(0x0112_a914, &[1]);
        m.u16(LIBRA_CHR, 20);
        let st = read(&m, 104);
        assert!(st.scan_open);
        assert_eq!((st.scan_hp, st.scan_overkill), (1400, 0), "no overkills: the popup still opens");
        assert!(st.no_overkill);
        m.put(0x0112_a914, &[0]);
        m.i32(LIBRA_AUTO, 1);
        assert_eq!(read(&m, 105).scan_overkill, 0, "auto-battle: no popup, nothing read");
    }

    /// Lane B319: the two overkill words and the second flags byte sit at the
    /// end of the (grown) header, after the reserved word; the rest of the
    /// layout is where it was.
    #[test]
    fn overkill_words_pack_at_the_end_of_the_header() {
        let mut st = State {
            target_overkill: 1234,
            scan_overkill: 56_789,
            ..State::default()
        };
        let wire = encode(&st);
        assert_eq!(wire.len(), HEADER, "no payload: the header alone");
        assert_eq!(u16::from_le_bytes([wire[4], wire[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([wire[6], wire[7]]) as usize, HEADER);
        assert_eq!(&wire[50..52], &[0, 0], "the reserved word is still 0");
        assert_eq!(i32::from_le_bytes(wire[52..56].try_into().unwrap()), 1234);
        assert_eq!(i32::from_le_bytes(wire[56..60].try_into().unwrap()), 56_789);
        assert_eq!(wire[60], 0, "no NO_OVERKILL flag");
        let plain = encode(&State::default());
        assert_eq!(i32::from_le_bytes(plain[52..56].try_into().unwrap()), 0, "a default state packs 0");
        assert_eq!(i32::from_le_bytes(plain[56..60].try_into().unwrap()), 0);
        assert_eq!(plain[60], 0);
        st.no_overkill = true;
        let wire = encode(&st);
        assert_eq!(wire[60], FLAG_NO_OVERKILL, "the flag is bit 0 of byte 60 and nothing else");
        assert_eq!(&wire[..52], &plain[..52], "the first 52 bytes are unchanged by the new fields");
    }

    /// Only actors `0..0x12` give the party Sensor: one in slot 0x12 or a
    /// fiend with the bit does not; the bit is bit 0 of `+0x6bc`, no other.
    #[test]
    fn sensor_holders_are_party_slots_with_bit_zero() {
        let m = battle_fixture(false);
        m.put(actor(0x11) + 0xdc8, &[1]);
        m.u16(actor(0x11) + 0x6bc, 0x8000 | 0x0002);
        assert!(!read(&m, 31).party_sensor, "other ability bits are not Sensor");
        m.put(actor(0x12) + 0xdc8, &[1]);
        m.u16(actor(0x12) + 0x6bc, 1);
        m.u16(actor(21) + 0x6bc, 1);
        m.put(actor(21) + 0xdc8, &[1]);
        assert!(!read(&m, 32).party_sensor, "slot 0x12 and fiends don't count");
        m.u16(actor(0x11) + 0x6bc, 1);
        assert!(read(&m, 33).party_sensor, "slot 0x11 (the last aeon slot) counts");
        // out of battle (+0xdc8 0): MsAutoCommandStatusCheck fails
        m.put(actor(0x11) + 0xdc8, &[0]);
        assert!(!read(&m, 34).party_sensor);
    }

    /// The target must be a fiend slot `0x14..=0x1b`: a party member, the
    /// slot after the last fiend and the group value `0xff` show nothing.
    #[test]
    fn only_fiend_slots_are_targets() {
        let m = battle_fixture(true);
        for (t, ok) in [(0x13u16, false), (0x14, true), (0x1b, true), (0x1c, false), (1, false), (0xff, false)] {
            m.u16(TARGET_CHR, t);
            m.i32(actor(u32::from(t)) + 0x594, 99);
            let st = read(&m, 40);
            assert_eq!(st.show_info, ok, "target {t:#x}");
            assert_eq!(st.target_actor != 0xff, ok, "target {t:#x}");
            if !ok {
                assert_eq!((st.target_hp, st.target_max_hp), (0, 0));
            }
        }
    }

    /// Info shows only while the window at `g_BtlActionDepth` is a target
    /// pick (kind 1): another kind, another depth's pick, or depth -1 hide it.
    #[test]
    fn info_needs_a_target_pick_at_the_current_depth() {
        let m = battle_fixture(true);
        assert!(read(&m, 50).show_info);
        m.put(BTL_LEVEL_KIND + BTL_LEVEL, &[2]);
        assert!(!read(&m, 51).show_info, "a list, not a target pick");
        m.put(BTL_LEVEL_KIND, &[1]);
        assert!(!read(&m, 52).show_info, "a pick at depth 0 while depth 1 is current");
        m.put(BTL_ACTION_DEPTH, &[0]);
        assert!(read(&m, 53).show_info);
        m.put(BTL_ACTION_DEPTH, &[0xff]);
        assert!(!read(&m, 54).show_info, "depth -1: no window");
    }

    /// Outside a battle (status 0, or no actor table) nothing is read; a
    /// Scan state without a valid actor opens nothing.
    #[test]
    fn nothing_outside_battle_or_for_a_bad_scan_actor() {
        let m = battle_fixture(true);
        m.put(0x0112_a8e0, &[0]);
        let st = read(&m, 60);
        assert_eq!(st, State { update: 60, ..State::default() });
        m.put(0x0112_a8e0, &[1]);
        m.u32(0x0113_34d4, 0);
        assert_eq!(read(&m, 61), State { update: 61, ..State::default() });
        m.u32(0x0113_34d4, TOP);
        m.u16(LIBRA_STATE, 4);
        m.u16(LIBRA_CHR, 0xffff);
        assert!(!read(&m, 62).scan_open, "LIBRA_CHR -1");
        m.u16(LIBRA_CHR, 20);
        for (state, open) in [(1u16, false), (2, true), (6, true), (7, false)] {
            m.u16(LIBRA_STATE, state);
            assert_eq!(read(&m, 63).scan_open, open, "state {state}");
        }
        m.i32(LIBRA_AUTO, 1);
        assert!(!read(&m, 64).scan_open, "auto-battle hides the Scan window");
    }

    #[test]
    fn scan_popup_reads_full_stats_immunities_and_help_and_roundtrips() {
        let m = battle_fixture(false);
        m.u16(LIBRA_STATE, 4);
        m.u16(LIBRA_CHR, 20);
        m.u16(LIBRA_LINE_COUNT, 1);
        m.u16(LIBRA_LINES, 0x1009);
        m.i32(actor(20) + 0x5a4, 1234);
        let st = read(&m, 20);
        assert!(st.scan_open);
        assert_eq!((st.scan_actor, st.scan_state), (20, 4));
        assert_eq!((st.scan_hp, st.scan_max_hp, st.scan_str, st.scan_mag), (1400, 1800, 18, 12));
        assert_eq!(st.scan_overkill, 1234);
        assert_eq!(st.scan_name, vec![0x56, 0x70, 0x81]);
        assert_eq!(st.scan_help, vec![0x71, 0x72, 0x73, 0x74]);
        assert_eq!(st.scan_immunities, vec![vec![0x50, 0x51]]);

        let wire = encode(&st);
        assert_eq!(&wire[..4], b"FXSN");
        assert_eq!(u16::from_le_bytes([wire[4], wire[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([wire[6], wire[7]]) as usize, HEADER);
        assert_eq!(u32::from_le_bytes(wire[8..12].try_into().unwrap()), 20);
        assert_eq!(wire[12] & FLAG_SCAN_OPEN, FLAG_SCAN_OPEN);
        assert_eq!(wire[29], 20);
        assert_eq!(i16::from_le_bytes([wire[30], wire[31]]), 4);
        assert_eq!(i32::from_le_bytes(wire[32..36].try_into().unwrap()), 1400);
        assert_eq!(i32::from_le_bytes(wire[36..40].try_into().unwrap()), 1800);
        assert_eq!((wire[40], wire[41]), (18, 12));
        assert_eq!((wire[46], wire[47]), (3, 1));
        assert_eq!(u16::from_le_bytes([wire[48], wire[49]]), 4);
        // lane B319: the overkill words end the header; the payload starts after them
        assert_eq!(i32::from_le_bytes(wire[52..56].try_into().unwrap()), 0, "no aim shown without Sensor");
        assert_eq!(i32::from_le_bytes(wire[56..60].try_into().unwrap()), 1234);
        // payload: scan_name (3) + scan_help (4) + 1 immunity (1 len + 2 bytes) = 10 bytes
        assert_eq!(wire.len(), HEADER + 10);
        assert_eq!(&wire[HEADER..HEADER + 3], &[0x56, 0x70, 0x81]);
        assert_eq!(&wire[HEADER + 3..HEADER + 7], &[0x71, 0x72, 0x73, 0x74]);
        assert_eq!(&wire[HEADER + 7..HEADER + 10], &[2, 0x50, 0x51]);
    }

    /// The always-on Sensor fixture: nobody in the party holds Sensor, and the
    /// aim is at Garuda (slot 20), Poisoned and Hasted.
    fn always_sensor_fixture() -> Fake {
        let m = battle_fixture(false);
        m.u16(actor(20) + 0x606, 1 << 3); // Poison -> 0x1009
        m.put(actor(20) + 0x608 + 12, &[1]); // Haste -> 0x101e
        m
    }

    /// Holds `always_sensor_test_lock()` with the setting free to change, and
    /// puts always-on Sensor back to its default (off) when dropped, pass or
    /// fail. The lock is a field, so it is released only after that: the next
    /// test to take it always finds the setting off.
    #[must_use]
    struct AlwaysSensorSetting {
        _lock: MutexGuard<'static, ()>,
    }

    impl AlwaysSensorSetting {
        fn hold() -> Self {
            Self {
                _lock: always_sensor_test_lock(),
            }
        }
    }

    impl Drop for AlwaysSensorSetting {
        fn drop(&mut self) {
            set_always_sensor(false);
        }
    }

    #[test]
    fn always_sensor_reveals_fiend_without_sensor_holder_and_never_mutates_memory() {
        let m = always_sensor_fixture();
        let before = m.0.borrow().clone();

        // Off matches today's behaviour: nothing revealed.
        let off = read_with_always_sensor(&m, 70, false);
        assert!(!off.party_sensor);
        assert!(!off.show_info);
        assert!(!off.show_help);
        assert_eq!((off.target_hp, off.target_max_hp), (0, 0));
        assert!(off.target_help.is_empty());
        assert!(off.target_statuses.is_empty());

        // On reveals HP, elements, statuses, and help even with nobody holding Sensor.
        let on = read_with_always_sensor(&m, 71, true);
        assert!(on.party_sensor);
        assert!(on.show_info);
        assert!(on.show_help);
        assert!(!on.target_scanned);
        assert!(!on.target_hidden);
        assert_eq!((on.target_hp, on.target_max_hp), (1400, 1800));
        assert_eq!(
            on.target_elements,
            Elements {
                weak: 0x03,
                absorb: 0x04,
                immune: 0x08,
                half: 0x00,
            }
        );
        assert_eq!(on.target_help, vec![0x61, 0x62, 0x63]);
        assert_eq!(
            on.target_statuses,
            vec![vec![0x50, 0x51], vec![0x52, 0x53, 0x54]]
        );
        assert_eq!(*m.0.borrow(), before, "always-sensor must never write game memory");
    }

    #[test]
    fn always_sensor_keeps_hidden_fiends_hidden_until_scanned() {
        let m = battle_fixture(false);
        // +0x5b8 bit 3 (STAT_SP_SEE_THROUGH): hidden from Sensor
        m.u16(actor(20) + 0x5b8, 1 << 3);
        let st = read_with_always_sensor(&m, 72, true);
        assert!(st.party_sensor);
        assert!(st.target_hidden);
        assert!(!st.show_info, "hidden fiend stays hidden from Always-on Sensor");
        assert_eq!((st.target_hp, st.target_max_hp), (0, 0));
        assert_eq!(st.target_elements, Elements::default());
        assert!(st.target_statuses.is_empty());
        assert!(st.show_help, "TOBtlCtrlInfoWinMes still shows hint as with real Sensor");

        // Once Scan sets +0x616 bit 0 (STAT_LIVE), info shows.
        m.u16(actor(20) + 0x616, 1);
        let scanned = read_with_always_sensor(&m, 73, true);
        assert!(scanned.target_scanned);
        assert!(scanned.show_info);
        assert_eq!((scanned.target_hp, scanned.target_max_hp), (1400, 1800));
    }

    #[test]
    fn always_sensor_respects_group_target_help_toggle_libra_auto_and_depth() {
        let m = battle_fixture(false);

        // Whole-side target (0xff) shows nothing.
        m.u16(TARGET_CHR, 0xff);
        let group = read_with_always_sensor(&m, 74, true);
        assert!(group.party_sensor);
        assert!(!group.show_info && !group.show_help);

        // Single target with help toggle off -> info shows, help hidden.
        m.u16(TARGET_CHR, 20);
        m.u32(SAVE_MENU, 0);
        let no_help = read_with_always_sensor(&m, 75, true);
        assert!(no_help.show_info && !no_help.show_help && !no_help.help_enabled);
        assert!(no_help.target_help.is_empty());

        // LIBRA_AUTO == 1 hides everything.
        m.u32(SAVE_MENU, HELP_TOGGLE);
        m.i32(LIBRA_AUTO, 1);
        let auto = read_with_always_sensor(&m, 76, true);
        assert!(!auto.show_info && !auto.show_help);

        // Not in target-pick mode hides info/help.
        m.i32(LIBRA_AUTO, 0);
        m.put(BTL_LEVEL_KIND + BTL_LEVEL, &[2]);
        let list = read_with_always_sensor(&m, 77, true);
        assert!(!list.show_info && !list.show_help);
    }

    /// `read()` forwards the process-wide setting at each call: with it off it
    /// is the plain read, with it on the always-on read, and for a fiend
    /// target the two differ. (`super::read` is that one; this module's `read`
    /// helper is the fixed-off reader.)
    #[test]
    fn read_forwards_the_always_sensor_setting() {
        let m = always_sensor_fixture();
        let before = m.0.borrow().clone();
        let _setting = AlwaysSensorSetting::hold();

        set_always_sensor(false);
        assert!(!always_sensor());
        let off = read_with_always_sensor(&m, 80, false);
        assert_eq!(super::read(&m, 80), off, "setting off: the plain read");

        set_always_sensor(true);
        assert!(always_sensor());
        let on = read_with_always_sensor(&m, 80, true);
        assert_eq!(super::read(&m, 80), on, "setting on: the always-on read");
        assert_ne!(on, off, "the fiend's info differs between the two settings");
        assert!(on.show_info && on.show_help, "on: info and help shown");
        assert_eq!((on.target_hp, on.target_max_hp), (1400, 1800));
        assert!(!off.show_info && !off.show_help, "off: nothing revealed");
        assert_eq!((off.target_hp, off.target_max_hp), (0, 0));

        // Read at each call, not once: off again right away.
        set_always_sensor(false);
        assert_eq!(super::read(&m, 80), off, "setting off again");
        assert_eq!(*m.0.borrow(), before, "read must not mutate game memory");
    }

    /// The guard leaves the setting off for the tests that follow, also when
    /// it had been turned on.
    #[test]
    fn always_sensor_setting_guard_puts_the_setting_back() {
        let setting = AlwaysSensorSetting::hold();
        set_always_sensor(true);
        assert!(always_sensor());
        drop(setting);
        // Read under the lock: another test may hold it and have the setting
        // on right now.
        let _next = always_sensor_test_lock();
        assert!(!always_sensor(), "dropped: always-on Sensor is off again");
    }
}
