/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B152, abilities-page): read-only state of FFX's Triangle-menu
 * Abilities page (MainMask bit 0x4, TkMenuCtrlAbility on the slot-2 record).
 * The game moves the cursors, switches members and casts through its normal
 * inputs; FFXU reads only. */
#ifndef FFX_UNITY_ABILITIES_H
#define FFX_UNITY_ABILITIES_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* ffxu_abilities_state (lane B152): copies the newest update's record ("FXAB",
 * version 1, 1232 bytes, little-endian) into out (cap >= 1232) while the page
 * is open, returning 1232; 0 without a game, without enough room, or shut.
 *
 * Header (80 bytes):
 *    0 u32 magic "FXAB"        4 u16 version (1)        6 u16 bytes (1232)
 *    8 u32 update             12 u16 flags:
 *                                0x01 open      0x02 list takes input (ctrl 4, window +0x28 2)
 *                                0x04 target window up (ctrl 7..=0xf)
 *                                0x08 target takes input (ctrl 0xb, window +0x28 5)
 *                                0x10 one target (0x0186a391)   0x20 aeons (target +0x58)
 *   14 u8  chr (the member shown)       15 u8 members (TkMenuGetPlayerListMax)
 *   16 u16 mp                           18 u16 max_mp (ply_save +0x20 / +0x28)
 *   20 u32 ctrl_state (record +0x1c)
 *   24 i16 cursor row (list window +0x48)   26 u8 column (+0x58: entry = column + 2 row)
 *   27 u8  visible lines (+0x3a)            28 i16 top line (+0x32)
 *   30 u16 lines (+0x30)                    32 u16 rows (0x0186a38c, at most 128)
 *   34 i8  target cursor (-1 none)          35 u8 recovery kind (0x0186a392)
 *   36 u16 target mask (0x0186a3a4)         38 u16 command (0x0186a3a8)
 *   40 u8  help_len (0..=128)               41 u8 targets (rows of the target window)
 *   42 u8  player_pos (the shown member's index in players)
 *   48 u8[8] players (g_TkMenuPlayers)
 *   56 u8[16] summons (the menu's aeons, read only while the target window lists them; 0xff else)
 *   80 u8[128] help (g_TkMenuHelpMessage, game-encoded)
 * Rows from 208, 8 bytes each (128 of them):
 *   +0 u16 command id   +2 u8 flags (0x01 usable: the game's own byte)
 *   +3 u8 MP cost (+0x25)   +4 u8 category (+0x17: 1 black, 2 white, 3 skill,
 *   14 special, 4 overdrive-style)   +5 u8 command flags (+0x22: 0x40 party
 *   use outside battle, 0x80 aeons)  +6 u8 recovery (+0x23)  +7 reserved */
int32_t ffxu_abilities_state(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
