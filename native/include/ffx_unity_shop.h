/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B102, shop): read-only snapshot of the game's active item or
 * weapon/armour shop (MainMask bits 0x2000 / 0x1000). The game runs all
 * state transitions, prices, gil and inventory changes; FFXU reads and draws. */
#ifndef FFX_UNITY_SHOP_H
#define FFX_UNITY_SHOP_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;
typedef struct ffxu_buf ffxu_buf;

/* ffxu_shop_state (lane B102): copies the newest update's shop state record
 * ("FXSH", version 1, little-endian) into a held buffer on g and returns 1
 * when a shop is open, or 0 without a game or when no shop is open (*out is
 * cleared). Valid until the next ffxu_* call on g.
 *
 * Wire format ("FXSH" v1, little-endian):
 *   Header (80 bytes):
 *      0 u8[4] magic "FXSH"      4 u16 version (1)      6 u16 flags:
 *        0x01 open  0x02 is_weapon_shop  0x04 ready  0x08 input_ready
 *        0x10 has_free_equip_slot  0x20 dialog_open  0x40 dialog_is_yesno
 *        0x80 list_scrolling
 *      8 u32 update             12 u32 shop_id         16 i32 shop_ratio
 *     20 u32 gil                24 u32 ctrl_state
 *     28 u8 page (0 closed/loading, 1 Command, 2 BuyList, 3 SellList,
 *                 4 BuyQty, 5 SellQty, 6 BuyConfirm, 7 EquipConfirm,
 *                 8 SellConfirm, 9 Notice)
 *     29 u8 active_tab (0 Buy, 1 Sell, 2 Exit)
 *     30 i8 cmd_answer          31 u8 list_columns (1 or 2)
 *     32 i16 cmd_cursor         34 i16 list_cursor     36 i16 list_first
 *     38 u16 list_visible       40 u16 list_count
 *     42 u16 equip_used         44 u16 equip_max (200)
 *     46 u16 dialog_cursor (0 Yes, 1 No)
 *     48 i16 qty                50 i16 qty_max         52 u16 qty_owned
 *     54 u16 qty_item_id        56 i32 qty_unit_price  60 i32 qty_total
 *     64 u32 qty_gear_name_rec  68 u8 qty_owner_chr    69 u8 compare_chr
 *     70 u16 buy_count          72 u16 sell_count      74 u8[6] reserved
 *
 *   Party worn gear (offset 80..360, 14 x 20 bytes: chr 0..6, kind 0=weapon,1=armor):
 *      0 u8 valid  1 u8 join_flags  2 u16 slot_id  4 u32 gear_name_rec
 *      8 u8 formula  9 u8 power  10 u8 crit  11 u8 slots  12 u16[4] abilities
 *
 *   Strings (offset 360.., 7 length-prefixed game-encoded byte arrays: u16 len + bytes):
 *     help, cmd_label[0..3], dialog_text, dialog_yes, dialog_no
 *
 *   Buy entries (buy_count x 28 bytes), then Sell entries (sell_count x 28 bytes):
 *      0 u16 id  2 u8 flags (0x01 can_buy, 0x02 is_gear, 0x04 is_armor,
 *                            0x08 equipped, 0x10 sellable, 0x20 empty_slot)
 *      3 u8 held  4 i32 price  8 u32 gear_name_rec  12 u8 owner_chr
 *     13 u8 equipped_by  14 u8 formula  15 u8 power  16 u8 crit  17 u8 slots
 *     18 u16 equip_flags  20 u16[4] abilities
 */
int32_t ffxu_shop_state(ffxu_game *g, ffxu_buf *out);

#ifdef __cplusplus
}
#endif

#endif
