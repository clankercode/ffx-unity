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

/* ffxu_extra_menus_state (lane B196): copies the newest update's record
 * ("FXXM", version 1, 1512 bytes, little-endian) into out (cap >= 1512) while
 * one of those slots is open, returning 1512; 0 without a game, without
 * enough room, or shut.
 *
 * Header (104 bytes):
 *    0 u32 magic "FXXM"   4 u16 version (1)   6 u16 bytes (1512)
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
 *          rows (menu text 12), 3..12 the ten stat names (menu text 12, ids 0x10..0x19)
 *  744 64 rows of 12 bytes: u16 id (command / ability / gear id), u8 kind,
 *          u8 value (record index), u16 item, u8 count needed, u8 flags
 *          (0x01 item known, 0x02 gear), u16 gear name, u8 gear owner, u8 kana */
int32_t ffxu_extra_menus_state(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
