/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B196, aeon-tutorial): read-only state of the PS2 menu slots FFXU
 * had no page for: the aeon menu (slot 7), the customise menu (slot 9) and
 * slots 0, 0x14, 0x17; also whether the tutorial controller (slot 0x16) runs
 * them. FFXU reads only; the game moves its own cursors. */
#ifndef FFX_UNITY_EXTRA_MENUS_H
#define FFX_UNITY_EXTRA_MENUS_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* ffxu_extra_menus_state (lane B196, v2 lane B211, v3 lane B410): copies the
 * newest update's record ("FXXM", version 3, 3300 bytes, little-endian) into
 * out (cap >= 3300) while one of those slots is open, returning 3300; 0 without
 * a game, without enough room, or shut. Bytes 0..1512 are version 1's layout.
 *
 * Header (104 bytes):
 *    0 u32 magic "FXXM"   4 u16 version (3)   6 u16 bytes (3300)
 *    8 u32 update        12 u16 flags: 0x01 open, 0x02 tutorial (slot 0x16 active), 0x04 kana
 *   14 u8  slot (7 aeons, 9 customise, 0/0x14/0x17 other)
 *   15 u8  focus: 0 other, 1 aeon commands, 2 aeon status, 3 aeon growth list,
 *          4 aeon stats, 5 customise gear list, 6 customise ability list, 7 aeon list
 *   16 u32 the slot's control state (record +0x1c)   20 u32 g_TkMenuMainActiveMask
 *   24 i32 tutorial choice (g_TkMenuTutoChoice, -1 none)   28 u32 tutorial control state
 *   32 u8  aeon (battler 8..17, 0xff none)  33 u8 aeons listed  34 u8 its index
 *   35 u8  command rows (0..3)  36 u8[3] their kinds (0 status, 1 growth items, 2 stats)
 *   40 u32 stat grow mask (0x0186a600)  44 u32 stat afford mask (0x0186a604)
 *   48 4 windows of 12 bytes: u8 present, i8 answer (+0x45), u16 rows (+0x30),
 *          i16 first (+0x32), i16 cursor (+0x48), u32 state (+0x28).
 *          Aeons: 0 sub-command (rows), 1 status, 2 growth list, 3 stats.
 *          Customise: 0 gear list, 2 ability list.
 *   96 u8  help_len   97 u8 rows   98 u8 labels   100 u16 row_base (first row index)
 *  104 u8[128] help (g_TkMenuHelpMessage, game-encoded)
 *  232 16 labels of 32 bytes (game-encoded, NUL-padded): 0..2 the aeon command
 *          rows (menu text 12), 3..12 the ten stat names (menu text 12, ids 0x10..0x19),
 *          13 and 14 the captions of the aeon's two command lists (menu text 11, 0x15/0x16)
 *  744 64 rows of 12 bytes: u16 id (command / ability / gear id), u8 kind,
 *          u8 value (record index), u16 item, u8 count needed, u8 flags
 *          (0x01 item known, 0x02 gear), u16 gear name, u8 gear owner, u8 kana
 *
 * Version 2/3 (lane B211, aeon-pages; lane B410, customize-gear-info):
 * 1512 aeon (24): u16 model id (MsGetChrID's table), u8 customise state (0x0186aa68),
 *          u8 command ids, u8 overdrive ids, 3 spare, u8[16] the aeons listed (0xff none)
 * 1536 10 stats of 16 bytes: u32 value drawn, u32 limit, u16 sphere item, u8 spheres
 *          needed (1..99), u8 rise, u8 spheres owned (at most 255),
 *          u8 flags (0x01 can still grow, 0x02 price known), 2 spare
 * 1696 u16[32] the aeon's first command list, then u16[16] its second (overdrives)
 * 1792 64 row extras of 20 bytes: u16[4] abilities (0xff empty), u8 slots, u8 wearer
 *          (equipped_by, 0xff none), u8 gear flags (record +3), u8 items owned (ability rows),
 *          u8 owner_chr (record +4, 0xff none), 3 spare, u32 sell_price (0xffffffff unknown,
 *          0 cannot sell, else MenuShop_WeaponSellPrice from arms_rate.bin)
 * 3072 gear (28): u8 valid, u8 kind (0 weapon), u16 id, u16 name, u8 owner, u8 kana,
 *          then a 20-byte row extra for the piece the ability list is for
 * 3100 yes/no window (200): u8 present, u8 choices (0 notice), u8 state (1..3),
 *          u8 text length, i16 cursor (0 Yes), u8 yes length, u8 no length,
 *          u8[128] text (expanded, game-encoded), u8[32] yes, u8[32] no */
int32_t ffxu_extra_menus_state(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
