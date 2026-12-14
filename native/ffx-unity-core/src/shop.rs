// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B102, shop).

//! Read-only reader for FFX's item shops (MainMask bit `0x2000`, slot `0xd`,
//! `TkMenuCtrlWShop` `0x008d9600`) and weapon/armour shops (MainMask bit
//! `0x1000`, slot `0xc`, `MenuWShop_Ctrl_008d6e40` `0x008d6e40`).
//!
//! Runs as an update-boundary observer on the game's main thread. While no shop
//! bit is set in `MENU_MAIN_ACTIVE_MASK`, it stays lock-free and does nothing.
//! Never writes to guest memory: every read goes through `Overlay` / `Source`,
//! and string macro expansion runs on a private overlay.
//!
//! Addresses come from `FFX.exe` via ffx-rust's `crates/ffx-menu/src/tk.rs`
//! and `crates/ffx-menu/src/wp5g_menu.rs`.

use std::path::Path;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::save::bridge::{ms_get_gil, ms_get_save_item_num, ms_get_save_weapon};
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};

/// `g_TkMenuMainMask`: bit `0x1000` (slot 12) weapon shop, `0x2000` (slot 13) item shop.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const WEAPON_SHOP_MASK: u32 = 0x1000;
const ITEM_SHOP_MASK: u32 = 0x2000;
const SHOP_MASK: u32 = WEAPON_SHOP_MASK | ITEM_SHOP_MASK;

/// `MENU_SLOTS` (`0x0184_0888`, 25 `u32` pointers): slot 12 weapon shop, 13 item shop.
const MENU_SLOTS: u32 = 0x0184_0888;
const SLOT_WEAPON_SHOP: u32 = 0xc;
const SLOT_ITEM_SHOP: u32 = 0xd;

/// Shared menu globals.
const MENU_HELP_MESSAGE: u32 = 0x0184_1c00;
const SUB_CMD_WINDOW: u32 = 0x023c_c128;
const YES_NO_WINDOW: u32 = 0x023c_c120;
const MENU_ITEM_LIST: u32 = 0x0159_7770;
const ATEL_SHOP_RATIO: u32 = 0x0132_6b6c;
const SAVE_MENU: u32 = 0x0113_079c;
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const LEVEL_SCALES: [u32; 3] = [0x00b3_eb58, 0x00b3_eb94, 0x00b3_eb98];

/// Item shop globals (`TkMenuCtrlWShop`, `0x008d9600`).
const ISHOP_ID: u32 = 0x0186_ac20;
const ISHOP_COUNT: u32 = 0x0186_ac24;
const ISHOP_PRICE_TABLE: u32 = 0x0186_ac28;
const ISHOP_STOCK_TABLE: u32 = 0x0186_ac2c;
const ISHOP_BUY_WIN: u32 = 0x0186_ac34;
const ISHOP_SELL_WIN: u32 = 0x0186_ac38;
const ISHOP_BUY_QTY_WIN: u32 = 0x0186_ac3c;
const ISHOP_SELL_QTY_WIN: u32 = 0x0186_ac40;

/// Weapon/armour shop globals (`MenuWShop_Ctrl_008d6e40`, `0x008d6e40`).
const WSHOP_BUY_WIN: u32 = 0x0186_aaf0;
const WSHOP_SELL_WIN: u32 = 0x0186_aaf4;
const WSHOP_BUY_CONF_WIN: u32 = 0x0186_aaf8;
const WSHOP_SELL_CONF_WIN: u32 = 0x0186_aafc;
const WSHOP_COUNT: u32 = 0x0186_ab10;
const WSHOP_HAS_FREE_SLOT: u32 = 0x0186_ab14;
const WSHOP_BOUGHT_SLOT: u32 = 0x0186_ab18;
const WSHOP_ID: u32 = 0x0186_ab1c;
const WSHOP_CHR: u32 = 0x0186_aba0;
const WSHOP_PRICE_TABLE: u32 = 0x0186_aba4;
const WSHOP_STOCK_TABLE: u32 = 0x0186_aba8;
const WSHOP_GEAR_TABLE: u32 = 0x0186_abac;

/// Wire constants (`native/include/ffx_unity_shop.h`).
pub const MAGIC: [u8; 4] = *b"FXSH";
pub const VERSION: u16 = 1;
pub const HEADER_BYTES: usize = 80;
pub const WORN_SLOTS: usize = 14;
pub const WORN_BYTES: usize = 20;
pub const ENTRY_BYTES: usize = 28;
pub const MAX_BUY_ENTRIES: usize = 16;
pub const MAX_ITEM_SELL_ENTRIES: usize = 0x70;
pub const MAX_WEAPON_SELL_ENTRIES: usize = 200;
const MAX_TEXT_BYTES: u32 = 256;

/// Header flags (`ffx_unity_shop.h`).
pub const FLAG_OPEN: u16 = 0x01;
pub const FLAG_WEAPON_SHOP: u16 = 0x02;
pub const FLAG_READY: u16 = 0x04;
pub const FLAG_INPUT_READY: u16 = 0x08;
pub const FLAG_FREE_EQUIP_SLOT: u16 = 0x10;
pub const FLAG_DIALOG_OPEN: u16 = 0x20;
pub const FLAG_DIALOG_YESNO: u16 = 0x40;
pub const FLAG_LIST_SCROLLING: u16 = 0x80;

/// Entry flags (`ffx_unity_shop.h`).
pub const ENTRY_CAN_BUY: u8 = 0x01;
pub const ENTRY_IS_GEAR: u8 = 0x02;
pub const ENTRY_IS_ARMOR: u8 = 0x04;
pub const ENTRY_EQUIPPED: u8 = 0x08;
pub const ENTRY_SELLABLE: u8 = 0x10;
pub const ENTRY_EMPTY: u8 = 0x20;

/// Page identifiers (`ffx_unity_shop.h`).
pub const PAGE_CLOSED: u8 = 0;
pub const PAGE_COMMAND: u8 = 1;
pub const PAGE_BUY_LIST: u8 = 2;
pub const PAGE_SELL_LIST: u8 = 3;
pub const PAGE_BUY_QTY: u8 = 4;
pub const PAGE_SELL_QTY: u8 = 5;
pub const PAGE_BUY_CONFIRM: u8 = 6;
pub const PAGE_EQUIP_CONFIRM: u8 = 7;
pub const PAGE_SELL_CONFIRM: u8 = 8;
pub const PAGE_NOTICE: u8 = 9;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct WornGear {
    pub valid: u8,
    pub join_flags: u8,
    pub slot_id: u16,
    pub gear_name_rec: u32,
    pub formula: u8,
    pub power: u8,
    pub crit: u8,
    pub slots: u8,
    pub abilities: [u16; 4],
}

impl Default for WornGear {
    fn default() -> Self {
        Self {
            valid: 0,
            join_flags: 0,
            slot_id: 0xffff,
            gear_name_rec: 0,
            formula: 0,
            power: 0,
            crit: 0,
            slots: 0,
            abilities: [0xff; 4],
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ShopEntry {
    pub id: u16,
    pub flags: u8,
    pub held: u8,
    pub price: i32,
    pub gear_name_rec: u32,
    pub owner_chr: u8,
    pub equipped_by: u8,
    pub formula: u8,
    pub power: u8,
    pub crit: u8,
    pub slots: u8,
    pub equip_flags: u16,
    pub abilities: [u16; 4],
}

impl Default for ShopEntry {
    fn default() -> Self {
        Self {
            id: 0,
            flags: 0,
            held: 0,
            price: 0,
            gear_name_rec: 0,
            owner_chr: 0xff,
            equipped_by: 0xff,
            formula: 0,
            power: 0,
            crit: 0,
            slots: 0,
            equip_flags: 0,
            abilities: [0xff; 4],
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ShopState {
    pub flags: u16,
    pub update: u32,
    pub shop_id: u32,
    pub shop_ratio: i32,
    pub gil: u32,
    pub ctrl_state: u32,
    pub page: u8,
    pub active_tab: u8,
    pub cmd_answer: i8,
    pub list_columns: u8,
    pub cmd_cursor: i16,
    pub list_cursor: i16,
    pub list_first: i16,
    pub list_visible: u16,
    pub list_count: u16,
    pub equip_used: u16,
    pub equip_max: u16,
    pub dialog_cursor: u16,
    pub qty: i16,
    pub qty_max: i16,
    pub qty_owned: u16,
    pub qty_item_id: u16,
    pub qty_unit_price: i32,
    pub qty_total: i32,
    pub qty_gear_name_rec: u32,
    pub qty_owner_chr: u8,
    pub compare_chr: u8,
    pub worn: [WornGear; WORN_SLOTS],
    pub help: Vec<u8>,
    pub cmd_labels: [Vec<u8>; 3],
    pub dialog_text: Vec<u8>,
    pub dialog_yes: Vec<u8>,
    pub dialog_no: Vec<u8>,
    pub buy: Vec<ShopEntry>,
    pub sell: Vec<ShopEntry>,
}

impl Default for ShopState {
    fn default() -> Self {
        Self {
            flags: 0,
            update: 0,
            shop_id: 0,
            shop_ratio: 100,
            gil: 0,
            ctrl_state: 0,
            page: PAGE_CLOSED,
            active_tab: 0,
            cmd_answer: 0,
            list_columns: 1,
            cmd_cursor: 0,
            list_cursor: -1,
            list_first: 0,
            list_visible: 0,
            list_count: 0,
            equip_used: 0,
            equip_max: 200,
            dialog_cursor: 1,
            qty: 0,
            qty_max: 0,
            qty_owned: 0,
            qty_item_id: 0,
            qty_unit_price: 0,
            qty_total: 0,
            qty_gear_name_rec: 0,
            qty_owner_chr: 0xff,
            compare_chr: 0xff,
            worn: [WornGear::default(); WORN_SLOTS],
            help: Vec::new(),
            cmd_labels: [Vec::new(), Vec::new(), Vec::new()],
            dialog_text: Vec::new(),
            dialog_yes: Vec::new(),
            dialog_no: Vec::new(),
            buy: Vec::new(),
            sell: Vec::new(),
        }
    }
}

struct SourceReader<'a, S>(&'a S);

impl<S: Source> ffx_state::Reader for SourceReader<'_, S> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) -> bool {
        self.0.read(addr, out)
    }
}

fn excel_record<S: Source>(mem: &Overlay<'_, S>, id: i32, table: u32) -> Option<u32> {
    if table == 0 {
        return None;
    }
    let seg_count = mem.read::<i16>(table);
    if seg_count <= 0 || seg_count > 256 {
        return None;
    }
    let rec = ffx_kernel::bridge::excel_data(mem, id, table).0;
    (rec != 0).then_some(rec)
}

fn quarter_or_one(n: i32) -> i32 {
    let q = n / 4;
    if q == 0 { 1 } else { q }
}

fn scaled_price(base: i32, ratio: i32) -> i32 {
    let p = ratio.wrapping_mul(base) / 100;
    if p == 0 { 1 } else { p }
}

/// The three level scales `AbmapScaledLevelValue` reads (`0x00b3eb58`, `0x00b3eb94`, `0x00b3eb98`: 1.5, 3 and 5
/// in the game's data), as the bits they were read as.
type LevelScaleBits = [u32; 3];

fn level_scales_of(bits: LevelScaleBits) -> [f32; 3] {
    let mut scales = [1.5_f32, 3.0, 5.0];
    for (scale, bits) in scales.iter_mut().zip(bits.iter()) {
        if *bits != 0 {
            *scale = f32::from_bits(*bits);
        }
    }
    scales
}

fn scaled_level_value_of(sum: i32, slots: u32, empty: u32, scales: [f32; 3]) -> u32 {
    if empty == 4 {
        return 100_000;
    }
    let [a, b, c] = scales;
    let scales = [1.0_f32, 1.0_f32, a, b, c];
    let (Some(&ti), Some(&tj)) = (scales.get(slots as usize), scales.get(empty as usize)) else {
        return 0;
    };
    #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)]
    let v = (f64::from(ti) * f64::from(sum.wrapping_add(50) as f32) * f64::from(tj)) as i32;
    v.cast_unsigned()
}

fn weapon_value<S: Source>(
    mem: &Overlay<'_, S>,
    price_table: u32,
    slots: u8,
    abilities: &[u16; 4],
) -> u32 {
    gear_value_of(
        slots,
        abilities,
        level_scales_of(LEVEL_SCALES.map(|at| mem.read::<u32>(at))),
        |id| excel_record(mem, i32::from(id & 0xfff), price_table).map(|rec| mem.read::<u32>(rec)),
    )
}

/// `MenuShop_WeaponPrice`'s base value (`AbmapScaledLevelValue`): the prices of the piece's abilities within its
/// slot count, added, plus 50, times the scale of its slot count and of its empty slots.
fn gear_value_of(slots: u8, abilities: &[u16; 4], scales: [f32; 3], price: impl Fn(u16) -> Option<u32>) -> u32 {
    if slots > 4 {
        return 0;
    }
    let n = u32::from(slots);
    let mut empty = n;
    let mut sum = 0u32;
    for &id in abilities.iter().take(n as usize) {
        if id == 0 || id == 0xff {
            continue;
        }
        if let Some(p) = price(id) {
            sum = sum.wrapping_add(p);
        }
        empty = empty.saturating_sub(1);
    }
    scaled_level_value_of(sum.cast_signed(), n, empty, scales)
}

/// No record in the ability price table: an id the table does not know adds nothing.
const NO_PRICE: u32 = u32::MAX;

/// Archive path of category `0x2f` part 0 (`arms_rate.bin`): the ability base price table
/// `MenuWShop_Ctrl` reads into `WSHOP_PRICE_TABLE` (`cdrom.fnd` maps 0x2f/0 here).
const ARMS_RATE_PATH: &str = "ffx_ps2/ffx/master/jppc/battle/kernel/arms_rate.bin";

/// Lane B360: what the weapon shop's gear prices are made of (the ability price table `arms_rate.bin` and the
/// `.rdata` level scales). Loaded read-only from `data/FFX_Data.vbf` at game boot so battle results rows show
/// sell values immediately without visiting a weapon shop first, and refreshed once if a weapon shop opens later
/// (so any modded `arms_rate.bin` loaded by the game is reflected too).
#[derive(Clone, PartialEq, Eq)]
pub(crate) struct GearPrices {
    /// The first word of each ability's record by `id & 0xfff`; [`NO_PRICE`] where the table has none.
    prices: Box<[u32; 0x1000]>,
    scales: LevelScaleBits,
    from_shop: bool,
}

impl GearPrices {
    /// Parses `arms_rate.bin` (a kernel Excel table whose records start with a little-endian `u32` base price).
    /// Out-of-range IDs fall back to segment 0's first record, matching `TkMn2GetExcelData` / `MsGetExcelData`.
    pub(crate) fn from_table_bytes(bytes: &[u8], scales: LevelScaleBits) -> Option<Self> {
        let table = ffx_kernel::Table::parse(bytes).ok()?;
        let first_seg = table.segments().first()?;
        if first_seg.record_size < 4 || first_seg.is_empty() {
            return None;
        }
        let first_rec = table.record(first_seg.first)?;
        let fallback = u32::from_le_bytes(first_rec.get(0..4)?.try_into().ok()?);
        let mut prices = Box::new([fallback; 0x1000]);
        for id in table.ids() {
            let idx = usize::from(id);
            if idx >= prices.len() {
                continue;
            }
            if let Some(word) = table.record(id).and_then(|r| r.get(0..4))
                && let Ok(raw) = <[u8; 4]>::try_from(word)
            {
                prices[idx] = u32::from_le_bytes(raw);
            }
        }
        Some(Self {
            prices,
            scales,
            from_shop: false,
        })
    }

    pub(crate) fn read_shared<S: Source>(mem: &Overlay<'_, S>, price_table: u32) -> Self {
        let mut prices = Box::new([NO_PRICE; 0x1000]);
        for (id, slot) in prices.iter_mut().enumerate() {
            let id = i32::try_from(id).unwrap_or(i32::MAX);
            if let Some(rec) = excel_record(mem, id, price_table) {
                *slot = mem.read::<u32>(rec);
            }
        }
        Self {
            prices,
            scales: LEVEL_SCALES.map(|at| mem.read::<u32>(at)),
            from_shop: true,
        }
    }

    /// `MenuShop_WeaponSellPrice` of a piece whose save record has the flag byte `flags` (`+3`; `0xd` set: it
    /// cannot be sold, 0), the slot count `slots` (`+0xb`) and these abilities: a quarter of [`gear_value_of`], at
    /// least 1. The number the shop's Sell list shows.
    pub(crate) fn sell_price(&self, flags: u8, slots: u8, abilities: &[u16; 4]) -> u32 {
        if flags & 0xd != 0 {
            return 0;
        }
        let value = gear_value_of(slots, abilities, level_scales_of(self.scales), |id| {
            match self.prices[usize::from(id & 0xfff)] {
                NO_PRICE => None,
                p => Some(p),
            }
        });
        u32::try_from(quarter_or_one(value.cast_signed())).unwrap_or(1)
    }
}

fn gear_prices_cell() -> &'static Mutex<Option<GearPrices>> {
    static V: OnceLock<Mutex<Option<GearPrices>>> = OnceLock::new();
    V.get_or_init(|| Mutex::new(None))
}

/// Keeps the shop's price inputs once the weapon shop is ready (`ready == true`, states `7..=0x21`):
/// refreshes once from `WSHOP_PRICE_TABLE` so any modded `arms_rate.bin` loaded by the game takes effect.
fn keep_gear_prices<S: Source>(mem: &Overlay<'_, S>, price_table: u32) {
    let mut kept = gear_prices_cell().lock().unwrap_or_else(PoisonError::into_inner);
    if kept.as_ref().is_some_and(|k| k.from_shop) || price_table == 0 {
        return;
    }
    let segments = mem.read::<i16>(price_table);
    if (1..=256).contains(&segments) {
        *kept = Some(GearPrices::read_shared(mem, price_table));
    }
}

/// Loads the ability price table (`arms_rate.bin`) read-only from `game_dir/data/FFX_Data.vbf`.
pub(crate) fn load_gear_prices_from_game_dir(game_dir: &Path, scales: LevelScaleBits) -> bool {
    let vbf_path = game_dir.join("data").join("FFX_Data.vbf");
    let Ok(archive) = ffx_vbf::Archive::open(&vbf_path) else {
        return false;
    };
    let Some(entry) = archive.find(ARMS_RATE_PATH) else {
        return false;
    };
    let Ok(bytes) = archive.read(entry) else {
        return false;
    };
    let Some(prices) = GearPrices::from_table_bytes(&bytes, scales) else {
        return false;
    };
    *gear_prices_cell().lock().unwrap_or_else(PoisonError::into_inner) = Some(prices);
    true
}

/// Loads the ability price table from `game_dir` and the `.rdata` level scales from `arena` at game boot
/// (read-only, bounds-checked against `arena.is_mapped`).
pub(crate) fn load_gear_prices_from_game(game_dir: &Path, arena: &Arena) -> bool {
    let scales = LEVEL_SCALES.map(|at| {
        if arena.is_mapped(at, 4) {
            let mut b = [0u8; 4];
            arena.read_bytes(at, &mut b);
            u32::from_le_bytes(b)
        } else {
            0
        }
    });
    load_gear_prices_from_game_dir(game_dir, scales)
}

/// Runs `f` on the kept gear prices (`None` if neither game data nor a weapon shop has loaded them).
pub(crate) fn with_gear_prices<R>(f: impl FnOnce(Option<&GearPrices>) -> R) -> R {
    f(gear_prices_cell().lock().unwrap_or_else(PoisonError::into_inner).as_ref())
}

fn pack_gear_name(name: u16, character: u8, kana: u8) -> u32 {
    u32::from(name) | (u32::from(character) << 16) | (u32::from(kana) << 24) | (1 << 31)
}

fn read_gear_bytes<S: Source>(mem: &Overlay<'_, S>, addr: u32) -> [u8; 22] {
    mem.read::<[u8; 22]>(addr)
}

fn decode_abilities(r: &[u8; 22]) -> [u16; 4] {
    [
        u16::from_le_bytes([r[0xe], r[0xf]]),
        u16::from_le_bytes([r[0x10], r[0x11]]),
        u16::from_le_bytes([r[0x12], r[0x13]]),
        u16::from_le_bytes([r[0x14], r[0x15]]),
    ]
}

fn read_raw_text<S: Source>(source: &S, addr: u32, language: u8) -> Vec<u8> {
    if addr == 0 {
        return Vec::new();
    }
    let reader = SourceReader(source);
    crate::message_text::expand_game_text(&reader, language, addr, MAX_TEXT_BYTES)
}

fn read_plain_text<S: Source>(mem: &Overlay<'_, S>, addr: u32) -> Vec<u8> {
    if addr == 0 {
        return Vec::new();
    }
    let mut out = Vec::new();
    let mut i = 0u32;
    while i < MAX_TEXT_BYTES {
        let len = ffx_system::msg::skip_code(|j| {
            if i + j < MAX_TEXT_BYTES {
                mem.read::<u8>(addr.wrapping_add(i + j))
            } else {
                0
            }
        });
        if len == 0 || i + len > MAX_TEXT_BYTES {
            break;
        }
        for k in 0..len {
            out.push(mem.read::<u8>(addr.wrapping_add(i + k)));
        }
        i += len;
    }
    out
}

fn read_worn_gear<S: Source>(mem: &mut Overlay<'_, S>, kana: u8) -> [WornGear; WORN_SLOTS] {
    let mut worn = [WornGear::default(); WORN_SLOTS];
    for chr in 0..7u32 {
        let base = PLY_SAVE + chr * PLY_SAVE_SIZE;
        let join_flags = mem.read::<u8>(base + 0x2c);
        for armor in 0..2u32 {
            let slot = mem.read::<u8>(base + 0x2d + armor);
            let idx = (chr * 2 + armor) as usize;
            worn[idx].join_flags = join_flags;
            if slot == 0xff {
                continue;
            }
            let gear_id = 0x5000u16 | u16::from(slot);
            let ptr = ms_get_save_weapon(mem, u32::from(gear_id), 0);
            if ptr == 0 || mem.read::<u8>(ptr.wrapping_add(2)) == 0 {
                continue;
            }
            let r = read_gear_bytes(mem, ptr);
            let name = u16::from_le_bytes([r[0], r[1]]);
            worn[idx] = WornGear {
                valid: 1,
                join_flags,
                slot_id: gear_id,
                gear_name_rec: pack_gear_name(name, r[4], kana),
                formula: r[8],
                power: r[9],
                crit: r[0xa],
                slots: r[0xb],
                abilities: decode_abilities(&r),
            };
        }
    }
    worn
}

fn count_equip_used<S: Source>(mem: &mut Overlay<'_, S>) -> u16 {
    let mut used = 0u16;
    for slot in 0..200u32 {
        let ptr = ms_get_save_weapon(mem, 0x5000 + slot, 0);
        if ptr != 0 && mem.read::<u8>(ptr.wrapping_add(2)) != 0 {
            used += 1;
        }
    }
    used
}

fn read_list_window<S: Source>(mem: &Overlay<'_, S>, w: u32, s: &mut ShopState) {
    if w == 0 {
        return;
    }
    s.list_cursor = mem.read::<i16>(w.wrapping_add(0x48));
    s.list_first = mem.read::<i16>(w.wrapping_add(0x32));
    s.list_visible = mem.read::<u16>(w.wrapping_add(0x3a));
    s.list_count = mem.read::<u16>(w.wrapping_add(0x30));
    let target_first = mem.read::<i16>(w.wrapping_add(0x34));
    let scroll_timer = mem.read::<u16>(w.wrapping_add(0x46));
    if scroll_timer != 0 || s.list_first != target_first {
        s.flags |= FLAG_LIST_SCROLLING;
    }
}

/// Reads the active shop's full state from guest memory (read-only).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn read<S: Source>(source: &S, update: u32, language: u8) -> ShopState {
    let mut mem = Overlay::new(source);
    let mut s = ShopState {
        update,
        ..ShopState::default()
    };

    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    let is_weapon = (mask & WEAPON_SHOP_MASK) != 0;
    let is_item = (mask & ITEM_SHOP_MASK) != 0;
    if !is_weapon && !is_item {
        return s;
    }

    s.flags |= FLAG_OPEN;
    if is_weapon {
        s.flags |= FLAG_WEAPON_SHOP;
    }

    let slot = if is_weapon {
        SLOT_WEAPON_SHOP
    } else {
        SLOT_ITEM_SHOP
    };
    let ctrl_ptr = mem.read::<u32>(MENU_SLOTS + slot * 4);
    s.ctrl_state = if ctrl_ptr != 0 {
        mem.read::<u32>(ctrl_ptr.wrapping_add(0x1c))
    } else {
        0
    };

    s.gil = ms_get_gil(&mem);
    let ratio = mem.read::<i32>(ATEL_SHOP_RATIO);
    s.shop_ratio = if ratio == 0 { 100 } else { ratio };
    let kana = ((mem.read::<u32>(SAVE_MENU) >> 3) & 1) as u8;

    let sub_cmd = mem.read::<u32>(SUB_CMD_WINDOW);
    if sub_cmd != 0 {
        s.cmd_cursor = mem.read::<i16>(sub_cmd.wrapping_add(0x48));
        s.cmd_answer = mem.read::<i8>(sub_cmd.wrapping_add(0x45));
        let n = usize::from(mem.read::<u16>(sub_cmd.wrapping_add(0x30))).min(3);
        for (k, slot) in s.cmd_labels.iter_mut().enumerate().take(n) {
            let text_ptr = mem.read::<u32>(sub_cmd.wrapping_add(0x58 + (k as u32) * 12));
            *slot = read_plain_text(&mem, text_ptr);
        }
    }

    let help_ptr = mem.read::<u32>(MENU_HELP_MESSAGE);
    if help_ptr != 0 {
        s.help = read_raw_text(source, help_ptr, language);
    }

    // Yes/no or notice dialog (MN2_LIST_MAX2, 0x023cc120).
    let yn = mem.read::<u32>(YES_NO_WINDOW);
    let mut yn_state = 0u32;
    if yn != 0 {
        let closing = mem.read::<u8>(yn.wrapping_add(0x41));
        let outcome = mem.read::<i8>(yn.wrapping_add(0x45));
        yn_state = mem.read::<u32>(yn.wrapping_add(0x28));
        if closing == 0 && outcome == 0 && matches!(yn_state, 1..=3) {
            s.flags |= FLAG_DIALOG_OPEN;
            s.dialog_cursor = mem.read::<u16>(yn.wrapping_add(0x48));
            let text_ptr = mem.read::<u32>(yn.wrapping_add(0x24));
            let yes_ptr = mem.read::<u32>(yn.wrapping_add(0x58));
            let no_ptr = mem.read::<u32>(yn.wrapping_add(0x5c));
            s.dialog_text = read_raw_text(source, text_ptr, language);
            if yes_ptr != 0 {
                s.flags |= FLAG_DIALOG_YESNO;
                s.dialog_yes = read_plain_text(&mem, yes_ptr);
                s.dialog_no = read_plain_text(&mem, no_ptr);
            }
        }
    }

    let sub_cmd_input_ready = sub_cmd != 0
        && mem.read::<u32>(sub_cmd.wrapping_add(0x28)) == 5
        && mem.read::<u16>(sub_cmd.wrapping_add(0x46)) == 0x1000
        && s.cmd_answer == 0;

    if is_weapon {
        read_weapon_shop(&mut mem, &mut s, kana, sub_cmd, sub_cmd_input_ready, yn_state);
    } else {
        read_item_shop(&mut mem, &mut s, sub_cmd, sub_cmd_input_ready, yn_state);
    }

    s
}

fn read_item_shop<S: Source>(
    mem: &mut Overlay<'_, S>,
    s: &mut ShopState,
    sub_cmd: u32,
    sub_cmd_input_ready: bool,
    yn_state: u32,
) {
    s.flags |= FLAG_FREE_EQUIP_SLOT;
    s.shop_id = mem.read::<u32>(ISHOP_ID);
    let price_table = mem.read::<u32>(ISHOP_PRICE_TABLE);
    let stock_table = mem.read::<u32>(ISHOP_STOCK_TABLE);
    let buy_win = mem.read::<u32>(ISHOP_BUY_WIN);
    let sell_win = mem.read::<u32>(ISHOP_SELL_WIN);
    let buy_qty_win = mem.read::<u32>(ISHOP_BUY_QTY_WIN);
    let sell_qty_win = mem.read::<u32>(ISHOP_SELL_QTY_WIN);

    let (page, tab, ready, input_ready) = match s.ctrl_state {
        0..=4 | 0x1e..=0x20 => (PAGE_CLOSED, 0, false, false),
        5..=7 => (
            PAGE_COMMAND,
            u8::try_from(s.cmd_cursor.clamp(0, 2)).unwrap_or(0),
            sub_cmd != 0,
            sub_cmd_input_ready,
        ),
        8..=0xc => (
            PAGE_BUY_LIST,
            0,
            true,
            buy_win != 0
                && mem.read::<u32>(buy_win.wrapping_add(0x28)) == 2
                && mem.read::<u16>(buy_win.wrapping_add(0x46)) == 0,
        ),
        0xd..=0xe => {
            if (s.flags & FLAG_DIALOG_OPEN) != 0 {
                (PAGE_NOTICE, 0, true, matches!(yn_state, 1..=2))
            } else {
                (PAGE_BUY_LIST, 0, true, false)
            }
        }
        0xf..=0x12 => {
            if buy_qty_win != 0 {
                (
                    PAGE_BUY_QTY,
                    0,
                    true,
                    mem.read::<u32>(buy_qty_win.wrapping_add(0x28)) == 3,
                )
            } else {
                (PAGE_BUY_LIST, 0, true, false)
            }
        }
        0x13..=0x17 => (
            PAGE_SELL_LIST,
            1,
            true,
            sell_win != 0
                && matches!(mem.read::<u32>(sell_win.wrapping_add(0x28)), 2 | 3)
                && mem.read::<u16>(sell_win.wrapping_add(0x46)) == 0,
        ),
        0x1a..=0x1d => {
            if sell_qty_win != 0 {
                (
                    PAGE_SELL_QTY,
                    1,
                    true,
                    mem.read::<u32>(sell_qty_win.wrapping_add(0x28)) == 3,
                )
            } else {
                (PAGE_SELL_LIST, 1, true, false)
            }
        }
        _ => (PAGE_CLOSED, 0, false, false),
    };
    s.page = page;
    s.active_tab = tab;
    if ready {
        s.flags |= FLAG_READY;
    }
    if input_ready {
        s.flags |= FLAG_INPUT_READY;
    }
    if !ready {
        return;
    }

    // Buy stock list (up to 16 items).
    if let Some(stock_rec) = excel_record(mem, s.shop_id.cast_signed(), stock_table) {
        let count_hint = usize::try_from(mem.read::<u32>(ISHOP_COUNT))
            .unwrap_or(MAX_BUY_ENTRIES)
            .min(MAX_BUY_ENTRIES);
        let limit = if count_hint == 0 {
            MAX_BUY_ENTRIES
        } else {
            count_hint
        };
        for i in 0..limit {
            let id = mem.read::<u16>(stock_rec.wrapping_add(2 + 2 * (i as u32)));
            if id == 0 || id == 0xff {
                break;
            }
            let base_price = excel_record(mem, i32::from(id & 0xfff), price_table)
                .map_or(0, |r| mem.read::<i32>(r));
            let price = scaled_price(base_price, s.shop_ratio);
            let held = ms_get_save_item_num(mem, u32::from(id)).min(99) as u8;
            let can_buy = held < 99 && price <= s.gil.cast_signed();
            let mut eflags = 0u8;
            if can_buy {
                eflags |= ENTRY_CAN_BUY;
            }
            s.buy.push(ShopEntry {
                id,
                flags: eflags,
                held,
                price,
                ..ShopEntry::default()
            });
        }
    }

    // Sell list (2-column inventory list when sell window is open).
    if sell_win != 0 {
        let count = usize::from(mem.read::<u16>(sell_win.wrapping_add(0x30)))
            .min(MAX_ITEM_SELL_ENTRIES);
        for k in 0..count {
            let at = MENU_ITEM_LIST + (k as u32) * 4;
            let id = mem.read::<u16>(at);
            let usable = mem.read::<u8>(at + 3) != 0;
            if id == 0 || !usable {
                s.sell.push(ShopEntry {
                    flags: ENTRY_EMPTY,
                    ..ShopEntry::default()
                });
                continue;
            }
            let base_price = excel_record(mem, i32::from(id & 0xfff), price_table)
                .map_or(0, |r| mem.read::<i32>(r));
            let sell_price = quarter_or_one(base_price);
            let held = ms_get_save_item_num(mem, u32::from(id)).min(99) as u8;
            s.sell.push(ShopEntry {
                id,
                flags: ENTRY_SELLABLE,
                held,
                price: sell_price,
                ..ShopEntry::default()
            });
        }
    }

    // Active list window geometry.
    if tab == 1 && sell_win != 0 {
        s.list_columns = 2;
        read_list_window(mem, sell_win, s);
    } else if buy_win != 0 {
        s.list_columns = 1;
        read_list_window(mem, buy_win, s);
    }

    // Quantity window (BuyQty or SellQty).
    let qty_win = match page {
        PAGE_BUY_QTY => buy_qty_win,
        PAGE_SELL_QTY => sell_qty_win,
        _ => 0,
    };
    if qty_win != 0 {
        let qty = mem.read::<i16>(qty_win.wrapping_add(0x48));
        let item_id = mem.read::<u32>(qty_win.wrapping_add(0x5c)) as u16;
        let unit_price = mem.read::<i32>(qty_win.wrapping_add(0x60));
        let owned = mem.read::<u32>(qty_win.wrapping_add(0x64)).min(99) as u16;
        let max = if page == PAGE_BUY_QTY {
            let by_gil = if unit_price > 0 {
                s.gil.cast_signed() / unit_price
            } else {
                0
            };
            by_gil.min(99i32.saturating_sub(i32::from(owned))).max(0)
        } else {
            i32::from(owned)
        };
        s.qty = qty;
        s.qty_max = i16::try_from(max).unwrap_or(99);
        s.qty_owned = owned;
        s.qty_item_id = item_id;
        s.qty_unit_price = unit_price;
        s.qty_total = i32::from(qty).wrapping_mul(unit_price);
    }
}

#[allow(clippy::too_many_lines)]
fn read_weapon_shop<S: Source>(
    mem: &mut Overlay<'_, S>,
    s: &mut ShopState,
    kana: u8,
    sub_cmd: u32,
    sub_cmd_input_ready: bool,
    yn_state: u32,
) {
    s.shop_id = mem.read::<u32>(WSHOP_ID);
    let has_free = mem.read::<u32>(WSHOP_HAS_FREE_SLOT) != 0;
    if has_free {
        s.flags |= FLAG_FREE_EQUIP_SLOT;
    }
    let price_table = mem.read::<u32>(WSHOP_PRICE_TABLE);
    let stock_table = mem.read::<u32>(WSHOP_STOCK_TABLE);
    let gear_table = mem.read::<u32>(WSHOP_GEAR_TABLE);
    let buy_win = mem.read::<u32>(WSHOP_BUY_WIN);
    let sell_win = mem.read::<u32>(WSHOP_SELL_WIN);
    let buy_conf_win = mem.read::<u32>(WSHOP_BUY_CONF_WIN);
    let sell_conf_win = mem.read::<u32>(WSHOP_SELL_CONF_WIN);

    let cmp_chr = mem.read::<u32>(WSHOP_CHR);
    s.compare_chr = if cmp_chr < 7 { cmp_chr as u8 } else { 0xff };

    let (page, tab, ready, input_ready) = match s.ctrl_state {
        0..=6 | 0x22..=0x24 => (PAGE_CLOSED, 0, false, false),
        7..=9 => (
            PAGE_COMMAND,
            u8::try_from(s.cmd_cursor.clamp(0, 2)).unwrap_or(0),
            sub_cmd != 0,
            sub_cmd_input_ready,
        ),
        0xa..=0xe => (
            PAGE_BUY_LIST,
            0,
            true,
            buy_win != 0
                && mem.read::<u32>(buy_win.wrapping_add(0x28)) == 2
                && mem.read::<u16>(buy_win.wrapping_add(0x46)) == 0,
        ),
        0xf..=0x10 => {
            if (s.flags & FLAG_DIALOG_OPEN) != 0 {
                (PAGE_NOTICE, 0, true, matches!(yn_state, 1..=2))
            } else {
                (PAGE_BUY_LIST, 0, true, false)
            }
        }
        0x11..=0x14 => {
            if (s.flags & FLAG_DIALOG_OPEN) != 0 {
                (PAGE_BUY_CONFIRM, 0, true, yn_state == 1)
            } else {
                (PAGE_BUY_LIST, 0, true, false)
            }
        }
        0x15..=0x16 => {
            if (s.flags & FLAG_DIALOG_OPEN) != 0 {
                (PAGE_EQUIP_CONFIRM, 0, true, yn_state == 1)
            } else {
                (PAGE_BUY_LIST, 0, true, false)
            }
        }
        0x17..=0x1b => (
            PAGE_SELL_LIST,
            1,
            true,
            sell_win != 0
                && mem.read::<u32>(sell_win.wrapping_add(0x28)) == 2
                && mem.read::<u16>(sell_win.wrapping_add(0x46)) == 0,
        ),
        0x1c..=0x1d => {
            if (s.flags & FLAG_DIALOG_OPEN) != 0 {
                (PAGE_NOTICE, 1, true, matches!(yn_state, 1..=2))
            } else {
                (PAGE_SELL_LIST, 1, true, false)
            }
        }
        0x1e..=0x21 => {
            if (s.flags & FLAG_DIALOG_OPEN) != 0 {
                (PAGE_SELL_CONFIRM, 1, true, yn_state == 1)
            } else {
                (PAGE_SELL_LIST, 1, true, false)
            }
        }
        _ => (PAGE_CLOSED, 0, false, false),
    };
    s.page = page;
    s.active_tab = tab;
    if ready {
        s.flags |= FLAG_READY;
    }
    if input_ready {
        s.flags |= FLAG_INPUT_READY;
    }
    if !ready {
        return;
    }

    // Lane B360: refresh cached gear prices once the shop is ready (states 7..=0x21), so any modded
    // arms_rate.bin loaded by the game is reflected too. Closing/unready states never touch the cache.
    keep_gear_prices(mem, price_table);

    s.worn = read_worn_gear(mem, kana);
    s.equip_used = count_equip_used(mem);
    s.equip_max = 200;

    // Buy stock list (up to 16 weapons/armours).
    if let Some(stock_rec) = excel_record(mem, s.shop_id.cast_signed(), stock_table) {
        let count_hint = usize::try_from(mem.read::<u32>(WSHOP_COUNT))
            .unwrap_or(MAX_BUY_ENTRIES)
            .min(MAX_BUY_ENTRIES);
        let limit = if count_hint == 0 {
            MAX_BUY_ENTRIES
        } else {
            count_hint
        };
        for i in 0..limit {
            let id = mem.read::<u16>(stock_rec.wrapping_add(2 + 2 * (i as u32)));
            if id == 0 {
                break;
            }
            let Some(rec) = excel_record(mem, i32::from(id & 0xfff), gear_table) else {
                continue;
            };
            let r = read_gear_bytes(mem, rec);
            let name = u16::from_le_bytes([r[0], r[1]]);
            let equip_flags = u16::from(r[3]);
            let chr = r[4];
            let armor = r[5];
            let abilities = decode_abilities(&r);
            let val = weapon_value(mem, price_table, r[0xb], &abilities);
            let price = scaled_price(val.cast_signed(), s.shop_ratio);
            let can_buy = has_free && price <= s.gil.cast_signed();
            let mut eflags = ENTRY_IS_GEAR;
            if can_buy {
                eflags |= ENTRY_CAN_BUY;
            }
            if armor != 0 {
                eflags |= ENTRY_IS_ARMOR;
            }
            s.buy.push(ShopEntry {
                id,
                flags: eflags,
                held: 0,
                price,
                gear_name_rec: pack_gear_name(name, chr, kana),
                owner_chr: chr,
                equipped_by: 0xff,
                formula: r[8],
                power: r[9],
                crit: r[0xa],
                slots: r[0xb],
                equip_flags,
                abilities,
            });
        }
    }

    // Sell list (owned equipment in MENU_ITEM_LIST when sell window is open).
    if sell_win != 0 {
        let count = usize::from(mem.read::<u16>(sell_win.wrapping_add(0x30)))
            .min(MAX_WEAPON_SELL_ENTRIES);
        for k in 0..count {
            let at = MENU_ITEM_LIST + (k as u32) * 4;
            let id = mem.read::<u16>(at);
            let sellable = mem.read::<u8>(at + 3) != 0;
            if id == 0 {
                s.sell.push(ShopEntry {
                    flags: ENTRY_IS_GEAR | ENTRY_EMPTY,
                    ..ShopEntry::default()
                });
                continue;
            }
            let ptr = ms_get_save_weapon(mem, u32::from(id), 0);
            if ptr == 0 || mem.read::<u8>(ptr.wrapping_add(2)) == 0 {
                s.sell.push(ShopEntry {
                    id,
                    flags: ENTRY_IS_GEAR | ENTRY_EMPTY,
                    ..ShopEntry::default()
                });
                continue;
            }
            let r = read_gear_bytes(mem, ptr);
            let name = u16::from_le_bytes([r[0], r[1]]);
            let equip_flags = u16::from(r[3]);
            let chr = r[4];
            let armor = r[5];
            let equipped_by = r[6];
            let abilities = decode_abilities(&r);
            let sell_price = if (r[3] & 0xd) != 0 {
                0
            } else {
                let val = weapon_value(mem, price_table, r[0xb], &abilities);
                quarter_or_one(val.cast_signed())
            };
            let mut eflags = ENTRY_IS_GEAR;
            if armor != 0 {
                eflags |= ENTRY_IS_ARMOR;
            }
            if equipped_by != 0xff {
                eflags |= ENTRY_EQUIPPED;
            }
            if sellable {
                eflags |= ENTRY_SELLABLE;
            }
            s.sell.push(ShopEntry {
                id,
                flags: eflags,
                held: 0,
                price: sell_price,
                gear_name_rec: pack_gear_name(name, chr, kana),
                owner_chr: chr,
                equipped_by,
                formula: r[8],
                power: r[9],
                crit: r[0xa],
                slots: r[0xb],
                equip_flags,
                abilities,
            });
        }
    }

    // Active list window geometry (always 1 column for weapon shops).
    s.list_columns = 1;
    if tab == 1 && sell_win != 0 {
        read_list_window(mem, sell_win, s);
    } else if buy_win != 0 {
        read_list_window(mem, buy_win, s);
    }

    // Confirm modal transaction info.
    match page {
        PAGE_BUY_CONFIRM if buy_conf_win != 0 => {
            let rec_ptr = mem.read::<u32>(buy_conf_win.wrapping_add(0x5c));
            let price = mem.read::<i32>(buy_conf_win.wrapping_add(0x60));
            s.qty = 1;
            s.qty_max = 1;
            s.qty_unit_price = price;
            s.qty_total = price;
            if rec_ptr != 0 {
                let r = read_gear_bytes(mem, rec_ptr);
                let name = u16::from_le_bytes([r[0], r[1]]);
                s.qty_gear_name_rec = pack_gear_name(name, r[4], kana);
                s.qty_owner_chr = r[4];
            }
        }
        PAGE_EQUIP_CONFIRM => {
            let bought_id = mem.read::<u32>(WSHOP_BOUGHT_SLOT);
            s.qty = 1;
            s.qty_max = 1;
            s.qty_item_id = bought_id as u16;
            let ptr = ms_get_save_weapon(mem, bought_id, 0);
            if ptr != 0 && mem.read::<u8>(ptr.wrapping_add(2)) != 0 {
                let r = read_gear_bytes(mem, ptr);
                let name = u16::from_le_bytes([r[0], r[1]]);
                s.qty_gear_name_rec = pack_gear_name(name, r[4], kana);
                s.qty_owner_chr = r[4];
            }
        }
        PAGE_SELL_CONFIRM if sell_conf_win != 0 => {
            let rec_ptr = mem.read::<u32>(sell_conf_win.wrapping_add(0x5c));
            let price = mem.read::<i32>(sell_conf_win.wrapping_add(0x60));
            let id = mem.read::<u32>(sell_conf_win.wrapping_add(0x6c));
            s.qty = 1;
            s.qty_max = 1;
            s.qty_item_id = id as u16;
            s.qty_unit_price = price;
            s.qty_total = price;
            if rec_ptr != 0 {
                let r = read_gear_bytes(mem, rec_ptr);
                let name = u16::from_le_bytes([r[0], r[1]]);
                s.qty_gear_name_rec = pack_gear_name(name, r[4], kana);
                s.qty_owner_chr = r[4];
            }
        }
        _ => {}
    }
}

fn push_bytes(out: &mut Vec<u8>, bytes: &[u8]) {
    let n = bytes.len().min(u16::MAX as usize);
    out.extend((n as u16).to_le_bytes());
    out.extend_from_slice(&bytes[..n]);
}

fn push_entry(out: &mut Vec<u8>, e: &ShopEntry) {
    let start = out.len();
    out.extend(e.id.to_le_bytes());
    out.push(e.flags);
    out.push(e.held);
    out.extend(e.price.to_le_bytes());
    out.extend(e.gear_name_rec.to_le_bytes());
    out.push(e.owner_chr);
    out.push(e.equipped_by);
    out.push(e.formula);
    out.push(e.power);
    out.push(e.crit);
    out.push(e.slots);
    out.extend(e.equip_flags.to_le_bytes());
    for a in e.abilities {
        out.extend(a.to_le_bytes());
    }
    debug_assert_eq!(out.len() - start, ENTRY_BYTES);
}

/// Encodes `ShopState` into the `"FXSH"` v1 binary wire format.
#[must_use]
pub fn encode(s: &ShopState) -> Vec<u8> {
    let buy_count = s.buy.len().min(MAX_BUY_ENTRIES);
    let sell_count = s.sell.len().min(MAX_WEAPON_SELL_ENTRIES);
    let cap = HEADER_BYTES
        + WORN_SLOTS * WORN_BYTES
        + 128
        + (buy_count + sell_count) * ENTRY_BYTES;
    let mut b = Vec::with_capacity(cap);

    // Header (80 bytes).
    b.extend(MAGIC);
    b.extend(VERSION.to_le_bytes());
    b.extend(s.flags.to_le_bytes());
    b.extend(s.update.to_le_bytes());
    b.extend(s.shop_id.to_le_bytes());
    b.extend(s.shop_ratio.to_le_bytes());
    b.extend(s.gil.to_le_bytes());
    b.extend(s.ctrl_state.to_le_bytes());
    b.push(s.page);
    b.push(s.active_tab);
    b.push(s.cmd_answer.cast_unsigned());
    b.push(s.list_columns);
    b.extend(s.cmd_cursor.to_le_bytes());
    b.extend(s.list_cursor.to_le_bytes());
    b.extend(s.list_first.to_le_bytes());
    b.extend(s.list_visible.to_le_bytes());
    b.extend(s.list_count.to_le_bytes());
    b.extend(s.equip_used.to_le_bytes());
    b.extend(s.equip_max.to_le_bytes());
    b.extend(s.dialog_cursor.to_le_bytes());
    b.extend(s.qty.to_le_bytes());
    b.extend(s.qty_max.to_le_bytes());
    b.extend(s.qty_owned.to_le_bytes());
    b.extend(s.qty_item_id.to_le_bytes());
    b.extend(s.qty_unit_price.to_le_bytes());
    b.extend(s.qty_total.to_le_bytes());
    b.extend(s.qty_gear_name_rec.to_le_bytes());
    b.push(s.qty_owner_chr);
    b.push(s.compare_chr);
    b.extend((buy_count as u16).to_le_bytes());
    b.extend((sell_count as u16).to_le_bytes());
    b.extend([0u8; 6]);
    debug_assert_eq!(b.len(), HEADER_BYTES);

    // Party worn gear (14 x 20 = 280 bytes).
    for w in &s.worn {
        let start = b.len();
        b.push(w.valid);
        b.push(w.join_flags);
        b.extend(w.slot_id.to_le_bytes());
        b.extend(w.gear_name_rec.to_le_bytes());
        b.push(w.formula);
        b.push(w.power);
        b.push(w.crit);
        b.push(w.slots);
        for a in w.abilities {
            b.extend(a.to_le_bytes());
        }
        debug_assert_eq!(b.len() - start, WORN_BYTES);
    }

    // 7 length-prefixed game strings.
    push_bytes(&mut b, &s.help);
    for label in &s.cmd_labels {
        push_bytes(&mut b, label);
    }
    push_bytes(&mut b, &s.dialog_text);
    push_bytes(&mut b, &s.dialog_yes);
    push_bytes(&mut b, &s.dialog_no);

    // Buy entries, then sell entries.
    for e in s.buy.iter().take(buy_count) {
        push_entry(&mut b, e);
    }
    for e in s.sell.iter().take(sell_count) {
        push_entry(&mut b, e);
    }
    b
}

/// Fast-path flag: false while no shop is open so the observer takes no lock.
static SHOP_OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<ShopState> {
    static STATE: OnceLock<Mutex<ShopState>> = OnceLock::new();
    STATE.get_or_init(Mutex::default)
}

/// Clears cached shop state on game stop.
pub fn reset() {
    SHOP_OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = ShopState::default();
    // (the kept gear prices belong to the game that stopped)
    *gear_prices_cell().lock().unwrap_or_else(PoisonError::into_inner) = None;
}

/// Whether a shop was open on the newest game update.
#[must_use]
pub fn is_open() -> bool {
    SHOP_OPEN.load(Ordering::Acquire)
}

/// The newest update's shop state.
#[must_use]
pub fn state() -> ShopState {
    newest().lock().unwrap_or_else(PoisonError::into_inner).clone()
}

/// Registers the update-boundary observer that reads shop state when open.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let mask = if arena.is_mapped(MENU_MAIN_MASK, 4) {
            let mut buf = [0u8; 4];
            arena.read_bytes(MENU_MAIN_MASK, &mut buf);
            u32::from_le_bytes(buf)
        } else {
            0
        };
        if (mask & SHOP_MASK) == 0 {
            if SHOP_OPEN.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) = ShopState {
                    update: snap.update,
                    ..ShopState::default()
                };
            }
            return;
        }
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read(&arena, snap.update, snap.world.language)
        }))
        .unwrap_or_else(|_| ShopState {
            update: snap.update,
            ..ShopState::default()
        });
        SHOP_OPEN.store((s.flags & FLAG_OPEN) != 0, Ordering::Release);
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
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
        fn u8(&self, at: u32, v: u8) {
            self.put(at, &[v]);
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn i16(&self, at: u32, v: i16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn i32(&self, at: u32, v: i32) {
            self.put(at, &v.to_le_bytes());
        }
        /// Builds a single-segment kernel excel table at `table_addr` with
        /// records starting at `first_id`, stride `stride`, data at `+0x20`.
        fn excel(&self, table_addr: u32, first_id: u16, records: &[&[u8]], stride: u16) {
            self.i16(table_addr, 1); // 1 segment
            self.u16(table_addr + 8, first_id);
            self.u16(table_addr + 10, first_id + (records.len() as u16) - 1);
            self.u16(table_addr + 12, stride);
            self.u16(table_addr + 14, 0);
            self.u32(table_addr + 16, 0x20);
            for (i, rec) in records.iter().enumerate() {
                self.put(table_addr + 0x20 + (i as u32) * u32::from(stride), rec);
            }
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            let mut all = true;
            for (i, b) in out.iter_mut().enumerate() {
                if let Some(&v) = m.get(&addr.wrapping_add(i as u32)) {
                    *b = v;
                } else {
                    *b = 0;
                    all = false;
                }
            }
            all
        }
    }

    #[test]
    fn closed_shop_reads_empty_and_encodes_header() {
        let f = Fake::default();
        let s = read(&f, 42, 1);
        assert_eq!(s.flags, 0);
        assert_eq!(s.page, PAGE_CLOSED);
        let bytes = encode(&s);
        assert_eq!(&bytes[0..4], b"FXSH");
        assert_eq!(u16::from_le_bytes([bytes[4], bytes[5]]), VERSION);
        assert_eq!(u32::from_le_bytes([bytes[8], bytes[9], bytes[10], bytes[11]]), 42);
    }

    #[test]
    fn item_shop_buy_qty_and_oaka_ratio_decode() {
        let f = Fake::default();
        // Item shop active (0x2000), slot 0xd controller at 0x200000, state 0x10 (BuyQty).
        f.u32(MENU_MAIN_MASK, ITEM_SHOP_MASK);
        f.u32(MENU_SLOTS + SLOT_ITEM_SHOP * 4, 0x20_0000);
        f.u32(0x20_0000 + 0x1c, 0x10);
        // Gil = 500, O'aka 70% discount.
        f.u32(0x0113_07d8, 500);
        f.i32(ATEL_SHOP_RATIO, 70);
        // Inventory: zero full ITEM_IDS (112 x u16) + ITEM_COUNTS (112 x u8) + USE_ITEM (0xff) so Fake::read succeeds.
        f.put(0x0113_095c, &[0u8; 224]);
        f.put(0x0113_0b5c, &[0u8; 112]);
        f.u16(0x0112_c948, 0xff);
        f.u16(0x0113_095c, 0x2000);
        f.u16(0x0113_095c + 2, 0x2006);
        f.u8(0x0113_0b5c, 3);
        f.u8(0x0113_0b5c + 1, 99);
        // Price table at 0x21_0000: item 0 = 50 gil, item 6 = 100 gil, item 1 = 1000 gil.
        let mut prices: Vec<[u8; 4]> = vec![0u32.to_le_bytes(); 8];
        prices[0] = 50u32.to_le_bytes();
        prices[1] = 1000u32.to_le_bytes();
        prices[6] = 100u32.to_le_bytes();
        let price_refs: Vec<&[u8]> = prices.iter().map(|p| p.as_slice()).collect();
        f.excel(0x21_0000, 0, &price_refs, 4);
        // Stock table at 0x22_0000: shop 1 sells [0x2000, 0x2001, 0x2006, 0].
        let mut stock = [0u8; 34];
        stock[2..4].copy_from_slice(&0x2000u16.to_le_bytes());
        stock[4..6].copy_from_slice(&0x2001u16.to_le_bytes());
        stock[6..8].copy_from_slice(&0x2006u16.to_le_bytes());
        f.excel(0x22_0000, 1, &[&stock], 34);
        f.u32(ISHOP_ID, 1);
        f.u32(ISHOP_COUNT, 3);
        f.u32(ISHOP_PRICE_TABLE, 0x21_0000);
        f.u32(ISHOP_STOCK_TABLE, 0x22_0000);

        // Buy list window at 0x23_0000.
        f.u32(ISHOP_BUY_WIN, 0x23_0000);
        f.u16(0x23_0000 + 0x30, 3);
        f.i16(0x23_0000 + 0x32, 0);
        f.i16(0x23_0000 + 0x34, 0);
        f.u16(0x23_0000 + 0x3a, 10);
        f.i16(0x23_0000 + 0x48, 0);

        // Buy qty window at 0x24_0000: buying 4 Potions at 35 gil each (held 3).
        f.u32(ISHOP_BUY_QTY_WIN, 0x24_0000);
        f.u32(0x24_0000 + 0x28, 3); // accepting input
        f.i16(0x24_0000 + 0x48, 4);
        f.u32(0x24_0000 + 0x5c, 0x2000);
        f.i32(0x24_0000 + 0x60, 35);
        f.u32(0x24_0000 + 0x64, 3);

        // Help string at 0x25_0000 ("Hi" = 0x57, 0x78, 0).
        f.put(0x25_0000, &[0x57, 0x78, 0x00]);
        f.u32(MENU_HELP_MESSAGE, 0x25_0000);

        let s = read(&f, 100, 1);
        assert_ne!(s.flags & FLAG_OPEN, 0);
        assert_eq!(s.flags & FLAG_WEAPON_SHOP, 0);
        assert_ne!(s.flags & FLAG_READY, 0);
        assert_ne!(s.flags & FLAG_INPUT_READY, 0);
        assert_eq!(s.page, PAGE_BUY_QTY);
        assert_eq!(s.shop_ratio, 70);
        assert_eq!(s.gil, 500);
        assert_eq!(s.buy.len(), 3);
        // Potion: 50 * 70 / 100 = 35, held 3, affordable.
        assert_eq!(s.buy[0].id, 0x2000);
        assert_eq!(s.buy[0].price, 35);
        assert_eq!(s.buy[0].held, 3);
        assert_ne!(s.buy[0].flags & ENTRY_CAN_BUY, 0);
        // Item 0x2001: 1000 * 70 / 100 = 700 > 500 gil, NOT affordable.
        assert_eq!(s.buy[1].price, 700);
        assert_eq!(s.buy[1].flags & ENTRY_CAN_BUY, 0);
        // Phoenix Down: held 99 -> NOT buyable even though 70 <= 500.
        assert_eq!(s.buy[2].price, 70);
        assert_eq!(s.buy[2].held, 99);
        assert_eq!(s.buy[2].flags & ENTRY_CAN_BUY, 0);
        // Qty picker: 4 x 35 = 140, max = floor(500/35) = 14.
        assert_eq!(s.qty, 4);
        assert_eq!(s.qty_max, 14);
        assert_eq!(s.qty_unit_price, 35);
        assert_eq!(s.qty_total, 140);
        assert_eq!(s.help, vec![0x57, 0x78]);
    }

    /// Serializes unit tests that mutate the global `gear_prices_cell()` cache.
    static GEAR_PRICES_TEST_LOCK: Mutex<()> = Mutex::new(());

    /// Lane B360: the prices kept while the shop runs are the ones its Sell list shows, so the results screen
    /// can price the gear it won with them later; nothing is kept before the shop has read its tables.
    #[test]
    fn kept_gear_prices_match_the_sell_list_once_the_shop_has_its_tables() {
        use ffx_battle::reward::bridge::{GEAR_RECORD, GEAR_RECORDS, SPOILS};
        let _guard = GEAR_PRICES_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset();
        let f = Fake::default();
        f.u32(MENU_MAIN_MASK, WEAPON_SHOP_MASK);
        f.u32(MENU_SLOTS + SLOT_WEAPON_SHOP * 4, 0x30_0000);
        f.u32(0x30_0000 + 0x1c, 0x17); // SellList: the tables were read at state 6
        f.u32(0x0113_07d8, 2000);
        f.i32(ATEL_SHOP_RATIO, 100);

        // Ability price table at 0x31_0000: ability 0x1e costs 200.
        let mut ab_prices: Vec<[u8; 4]> = vec![0u32.to_le_bytes(); 0x1f];
        ab_prices[0x1e] = 200u32.to_le_bytes();
        let ab_refs: Vec<&[u8]> = ab_prices.iter().map(|p| p.as_slice()).collect();
        f.excel(0x31_0000, 0, &ab_refs, 4);
        f.u32(WSHOP_PRICE_TABLE, 0x31_0000);

        // The sell window lists three pieces won in the last battle (`MsGetSaveWeapon(0x7000 + i)`): one with
        // Firestrike in 2 slots, one the flags refuse to sell, one with four empty slots.
        f.u32(WSHOP_SELL_WIN, 0x35_0000);
        f.u16(0x35_0000 + 0x30, 3);
        let mut record = [0u8; 22];
        record[2] = 1; // in use
        record[0xb] = 2; // 2 slots
        record[0xe..0x10].copy_from_slice(&0x801eu16.to_le_bytes());
        record[0x10..0x12].copy_from_slice(&0x00ffu16.to_le_bytes());
        for k in 0..3u32 {
            f.u16(MENU_ITEM_LIST + k * 4, u16::try_from(0x7000 + k).unwrap_or(0));
            f.u8(MENU_ITEM_LIST + k * 4 + 3, 1);
            f.put(SPOILS + GEAR_RECORDS + k * GEAR_RECORD, &record);
        }
        f.u8(SPOILS + GEAR_RECORDS + GEAR_RECORD + 3, 0x8); // cannot be sold
        f.put(SPOILS + GEAR_RECORDS + 2 * GEAR_RECORD + 0xe, &[0xff, 0, 0xff, 0, 0xff, 0, 0xff, 0]);
        f.u8(SPOILS + GEAR_RECORDS + 2 * GEAR_RECORD + 0xb, 4);

        assert!(with_gear_prices(|p| p.is_none()), "nothing is kept before the shop has read its tables");
        let s = read(&f, 300, 1);
        assert_eq!(s.page, PAGE_SELL_LIST);
        assert_eq!(s.sell.len(), 3);
        let kept = with_gear_prices(|p| p.cloned()).expect("kept once the shop has its tables");
        // (200 + 50) * 1.5 (2 slots) * 1.0 (1 filled) = 375, a quarter of it 93
        assert_eq!(s.sell[0].price, 93);
        assert_eq!(i32::try_from(kept.sell_price(0, 2, &[0x801e, 0xff, 0xff, 0xff])).unwrap(), s.sell[0].price);
        assert_eq!(s.sell[1].price, 0);
        assert_eq!(i32::try_from(kept.sell_price(0x8, 2, &[0x801e, 0xff, 0xff, 0xff])).unwrap(), s.sell[1].price);
        // four empty slots are worth 100,000 however many they hold
        assert_eq!(s.sell[2].price, 25_000);
        assert_eq!(i32::try_from(kept.sell_price(0, 4, &[0xff; 4])).unwrap(), s.sell[2].price);
        // an ability the price table does not know adds nothing: 50 * 1.5 * 1.0 = 75, a quarter of it 18
        assert_eq!(kept.sell_price(0, 2, &[0x80ff, 0xff, 0xff, 0xff]), 18);
        reset();
        assert!(with_gear_prices(|p| p.is_none()), "a game stop forgets them");
    }

    #[test]
    fn weapon_shop_reads_stock_prices_and_worn_compare() {
        let _guard = GEAR_PRICES_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset();
        let f = Fake::default();
        f.u32(MENU_MAIN_MASK, WEAPON_SHOP_MASK);
        f.u32(MENU_SLOTS + SLOT_WEAPON_SHOP * 4, 0x30_0000);
        f.u32(0x30_0000 + 0x1c, 0xc); // BuyList
        f.u32(0x0113_07d8, 2000);
        f.i32(ATEL_SHOP_RATIO, 100);
        f.u32(WSHOP_HAS_FREE_SLOT, 1);
        f.u32(WSHOP_ID, 2);
        f.u32(WSHOP_COUNT, 1);
        f.u32(WSHOP_CHR, 0); // Tidus

        // Ability price table at 0x31_0000: ability 0x8001 costs 200.
        let mut ab_prices: Vec<[u8; 4]> = vec![0u32.to_le_bytes(); 4];
        ab_prices[1] = 200u32.to_le_bytes();
        let ab_refs: Vec<&[u8]> = ab_prices.iter().map(|p| p.as_slice()).collect();
        f.excel(0x31_0000, 0, &ab_refs, 4);

        // Gear table at 0x32_0000: id 5 = Tidus weapon, 2 slots, ability[0]=0x8001, ability[1]=0xff (1 empty).
        // value = T[2] * (200 + 50) * T[1] = 1.5 * 250 * 1.0 = 375.
        let mut gear = [0u8; 22];
        gear[0..2].copy_from_slice(&12u16.to_le_bytes()); // w_name = 12
        gear[2] = 1; // in_use
        gear[4] = 0; // Tidus
        gear[5] = 0; // weapon
        gear[6] = 0xff;
        gear[8] = 1; // formula
        gear[9] = 16; // power
        gear[0xa] = 3; // crit
        gear[0xb] = 2; // 2 slots
        gear[0xe..0x10].copy_from_slice(&0x8001u16.to_le_bytes());
        gear[0x10..0x12].copy_from_slice(&0x00ffu16.to_le_bytes());
        f.excel(0x32_0000, 5, &[&gear], 22);

        // Stock table at 0x33_0000: shop 2 sells [5, 0].
        let mut stock = [0u8; 34];
        stock[2..4].copy_from_slice(&5u16.to_le_bytes());
        f.excel(0x33_0000, 2, &[&stock], 34);

        f.u32(WSHOP_PRICE_TABLE, 0x31_0000);
        f.u32(WSHOP_STOCK_TABLE, 0x33_0000);
        f.u32(WSHOP_GEAR_TABLE, 0x32_0000);

        // Buy window at 0x34_0000.
        f.u32(WSHOP_BUY_WIN, 0x34_0000);
        f.u32(0x34_0000 + 0x28, 2);
        f.u16(0x34_0000 + 0x30, 1);
        f.u16(0x34_0000 + 0x3a, 9);
        f.i16(0x34_0000 + 0x48, 0);

        // Tidus (chr 0) in party, wearing weapon slot 0 in g_Equipment (0x0113_0f2c).
        f.u8(PLY_SAVE + 0x2c, 0x11);
        f.u8(PLY_SAVE + 0x2d, 0);
        f.u8(PLY_SAVE + 0x2e, 0xff);
        let mut worn = [0u8; 22];
        worn[0..2].copy_from_slice(&1u16.to_le_bytes()); // Brotherhood
        worn[2] = 1; // in_use
        worn[4] = 0; // Tidus
        worn[5] = 0; // weapon
        worn[6] = 0; // equipped by Tidus
        worn[8] = 1;
        worn[9] = 14;
        worn[0xa] = 3;
        worn[0xb] = 1;
        worn[0xe..0x10].copy_from_slice(&0x8002u16.to_le_bytes());
        f.put(0x0113_0f2c, &worn);

        let s = read(&f, 200, 1);
        assert_ne!(s.flags & FLAG_WEAPON_SHOP, 0);
        assert_eq!(s.page, PAGE_BUY_LIST);
        assert_eq!(s.buy.len(), 1);
        assert_eq!(s.buy[0].price, 375);
        assert_eq!(s.buy[0].owner_chr, 0);
        assert_eq!(s.buy[0].power, 16);
        assert_eq!(s.buy[0].slots, 2);
        assert_eq!(s.buy[0].abilities[0], 0x8001);
        assert_ne!(s.buy[0].flags & ENTRY_CAN_BUY, 0);
        assert_eq!(s.worn[0].valid, 1);
        assert_eq!(s.worn[0].slot_id, 0x5000);
        assert_eq!(s.worn[0].power, 14);
        assert_eq!(s.worn[0].abilities[0], 0x8002);
        assert_eq!(s.equip_used, 1);

        let enc = encode(&s);
        assert_eq!(&enc[0..4], b"FXSH");
        assert!(enc.len() >= HEADER_BYTES + WORN_SLOTS * WORN_BYTES + ENTRY_BYTES);
    }

    #[test]
    fn arms_rate_table_parses_and_rejects_malformed_bytes() {
        // Malformed / truncated / short-record inputs refuse cleanly without panic.
        assert!(GearPrices::from_table_bytes(&[], [0; 3]).is_none());
        assert!(GearPrices::from_table_bytes(&[0; 20], [0; 3]).is_none());

        // Single-segment Excel table: ids 0..=2, stride 4, records [150, 200, 600].
        let mut bytes = vec![0u8; 20 + 12];
        bytes[0..2].copy_from_slice(&1u16.to_le_bytes()); // 1 segment
        bytes[8..10].copy_from_slice(&0u16.to_le_bytes()); // first = 0
        bytes[10..12].copy_from_slice(&2u16.to_le_bytes()); // last = 2
        bytes[12..14].copy_from_slice(&4u16.to_le_bytes()); // stride = 4
        bytes[14..16].copy_from_slice(&12u16.to_le_bytes()); // data_len = 12
        bytes[16..20].copy_from_slice(&20u32.to_le_bytes()); // data_off = 20
        bytes[20..24].copy_from_slice(&150u32.to_le_bytes());
        bytes[24..28].copy_from_slice(&200u32.to_le_bytes());
        bytes[28..32].copy_from_slice(&600u32.to_le_bytes());

        let prices = GearPrices::from_table_bytes(&bytes, [0; 3]).expect("valid arms_rate table");
        // 2 slots, ability 0x8001 (200) + 1 empty: (200 + 50) * 1.5 * 1.0 = 375 -> 93.
        assert_eq!(prices.sell_price(0, 2, &[0x8001, 0xff, 0xff, 0xff]), 93);
        // Out-of-range id 0x80ff falls back to segment 0 record 0 (150), matching TkMn2GetExcelData:
        // (150 + 50) * 1.5 * 1.0 = 300 -> 75.
        assert_eq!(prices.sell_price(0, 2, &[0x80ff, 0xff, 0xff, 0xff]), 75);
        // 0 slots: (0 + 50) * 1.0 * 1.0 = 50 -> 12.
        assert_eq!(prices.sell_price(0, 0, &[0xff; 4]), 12);
        // > 4 slots: AbmapScaledLevelValue returns 0 -> quarter_or_one(0) = 1.
        assert_eq!(prices.sell_price(0, 5, &[0x8001, 0x8002, 0xff, 0xff]), 1);
    }

    #[test]
    fn closing_or_unready_weapon_shop_never_overwrites_gear_prices() {
        let _guard = GEAR_PRICES_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset();
        let f = Fake::default();
        f.u32(MENU_MAIN_MASK, WEAPON_SHOP_MASK);
        f.u32(MENU_SLOTS + SLOT_WEAPON_SHOP * 4, 0x30_0000);
        f.u32(0x30_0000 + 0x1c, 0x22); // closing state: not ready
        let mut ab_prices: Vec<[u8; 4]> = vec![999u32.to_le_bytes(); 4];
        ab_prices[0] = 999u32.to_le_bytes();
        let ab_refs: Vec<&[u8]> = ab_prices.iter().map(|p| p.as_slice()).collect();
        f.excel(0x31_0000, 0, &ab_refs, 4);
        f.u32(WSHOP_PRICE_TABLE, 0x31_0000);

        let s = read(&f, 1, 1);
        assert_eq!(s.page, PAGE_CLOSED);
        assert!(with_gear_prices(|p| p.is_none()), "closing shop must not keep stale table");
    }

    #[test]
    fn gear_prices_load_from_game_data_without_shop_and_match_shop_sell_list() {
        use ffx_battle::reward::bridge::{GEAR_RECORD, GEAR_RECORDS, SPOILS};
        let Some(game_dir) = crate::test_support::game_dir(
            "shop::tests::gear_prices_load_from_game_data_without_shop_and_match_shop_sell_list",
        ) else {
            return;
        };
        let _guard = GEAR_PRICES_TEST_LOCK.lock().unwrap_or_else(PoisonError::into_inner);
        reset();
        // Missing dir fails cleanly.
        assert!(!load_gear_prices_from_game_dir(Path::new("/nonexistent-ffxu-dir"), [0; 3]));
        assert!(with_gear_prices(|p| p.is_none()));

        // Real game data loads arms_rate.bin without ever opening a weapon shop.
        assert!(load_gear_prices_from_game_dir(&game_dir, [0; 3]));
        let loaded = with_gear_prices(|p| p.cloned()).expect("loaded from VBF without shop");

        // Compare against shop::read's Sell list fed the exact same arms_rate.bin bytes in guest RAM,
        // across weapons & armour with 0-4 abilities and unsellable flags.
        let vbf = ffx_vbf::Archive::open(game_dir.join("data/FFX_Data.vbf")).unwrap();
        let entry = vbf.find(ARMS_RATE_PATH).expect("arms_rate.bin in VBF");
        let raw = vbf.read(entry).unwrap();

        let f = Fake::default();
        f.u32(MENU_MAIN_MASK, WEAPON_SHOP_MASK);
        f.u32(MENU_SLOTS + SLOT_WEAPON_SHOP * 4, 0x30_0000);
        f.u32(0x30_0000 + 0x1c, 0x17); // SellList
        f.put(0x31_0000, &raw);
        f.u32(WSHOP_PRICE_TABLE, 0x31_0000);
        f.u32(WSHOP_SELL_WIN, 0x35_0000);

        // 7 test pieces: weapon/armour, 0..=4 abilities, 0..=4 slots, 4 empty slots, unsellable flag.
        let cases: &[(u8, u8, u8, [u16; 4])] = &[
            (0, 0, 0, [0xff, 0xff, 0xff, 0xff]),           // 0-slot weapon, 0 abilities
            (0, 1, 1, [0x801e, 0xff, 0xff, 0xff]),         // 1-slot weapon, 1 ability
            (0, 0, 2, [0x801e, 0xff, 0xff, 0xff]),         // 2-slot weapon, 1 ability + 1 empty
            (0, 1, 3, [0x8001, 0x8005, 0xff, 0xff]),       // 3-slot armour, 2 abilities + 1 empty
            (0, 0, 4, [0x8001, 0x8005, 0x801e, 0xff]),     // 4-slot weapon, 3 abilities + 1 empty
            (0, 1, 4, [0x8001, 0x8005, 0x801e, 0x802a]),   // 4-slot armour, 4 abilities
            (0, 0, 4, [0xff, 0xff, 0xff, 0xff]),           // 4 empty slots -> 25,000
            (0x4, 0, 4, [0x8001, 0x8005, 0x801e, 0x802a]), // unsellable -> 0
        ];
        f.u16(0x35_0000 + 0x30, u16::try_from(cases.len()).unwrap());
        for (k, &(flags, armor, slots, abilities)) in cases.iter().enumerate() {
            let k32 = u32::try_from(k).unwrap();
            let mut rec = [0u8; 22];
            rec[2] = 1; // in use
            rec[3] = flags;
            rec[5] = armor;
            rec[0xb] = slots;
            for (j, a) in abilities.iter().enumerate() {
                rec[0xe + 2 * j..0x10 + 2 * j].copy_from_slice(&a.to_le_bytes());
            }
            f.u16(MENU_ITEM_LIST + k32 * 4, u16::try_from(0x7000 + k).unwrap());
            f.u8(MENU_ITEM_LIST + k32 * 4 + 3, 1);
            f.put(SPOILS + GEAR_RECORDS + k32 * GEAR_RECORD, &rec);
        }

        let s = read(&f, 10, 1);
        assert_eq!(s.sell.len(), cases.len());
        for (k, &(flags, _, slots, abilities)) in cases.iter().enumerate() {
            let from_vbf = loaded.sell_price(flags, slots, &abilities);
            assert_eq!(
                i32::try_from(from_vbf).unwrap(),
                s.sell[k].price,
                "case {k}: VBF price must match shop Sell list"
            );
            if flags & 0xd == 0 {
                assert!(from_vbf > 0 && from_vbf != crate::spoil_gear::SELL_UNKNOWN, "case {k} priced");
            } else {
                assert_eq!(from_vbf, 0, "case {k} unsellable");
            }
        }
        assert_eq!(loaded.sell_price(0, 4, &[0xff; 4]), 25_000);

        // And spoil_gear::read immediately produces the same known sell price without a shop.
        let m = Fake::default();
        m.u32(MENU_MAIN_MASK, 0x20000);
        m.u8(0x0231_0f72, 1);
        m.u16(0x0231_0f8e, 0x7000);
        let mut spoil = [0u8; 22];
        spoil[2] = 1;
        spoil[0xb] = 2;
        spoil[0xe..0x10].copy_from_slice(&0x801eu16.to_le_bytes());
        spoil[0x10..0x12].copy_from_slice(&0x00ffu16.to_le_bytes());
        m.put(SPOILS + GEAR_RECORDS, &spoil);
        let won = crate::spoil_gear::read(&m);
        assert_eq!(won.as_slice().len(), 1);
        assert_eq!(won.as_slice()[0].sell, loaded.sell_price(0, 2, &[0x801e, 0xff, 0xff, 0xff]));
        assert_ne!(won.as_slice()[0].sell, crate::spoil_gear::SELL_UNKNOWN);
        reset();
    }
}
