/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B117, formation): read-only state of FFX's Triangle-menu
 * Formation page (option menu id 6, TkMenuCtrlMain states 0x0a..=0x18).
 *
 * Formation keeps MainMask bit 0x2 (slot 1, g_TkMenuMainRecord); it does not
 * open a separate slot. The game handles all cursor movement and swaps through
 * normal inputs; FFXU reads only. */
#ifndef FFX_UNITY_FORMATION_H
#define FFX_UNITY_FORMATION_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* ffxu_formation_state (lane B117): copies the newest update's Formation state
 * record ("FXFM", version 1, 192 bytes, little-endian) into out (cap >= 192)
 * when Formation is open, returning 192; returns 0 without a game, without
 * enough room, or while Formation is closed.
 *
 * Layout (192 bytes, little-endian):
 *    0 u32 magic "FXFM"        4 u16 version (1)        6 u16 bytes (192)
 *    8 u32 update             12 u16 flags:
 *                                0x01 open (MainMask & 2 && ctrl in 0x0a..=0x18)
 *                                0x02 input_ready (ctrl is 0x0e or 0x14)
 *                                0x04 picking_second (swap_to >= 0)
 *   14 u8  list_max (g_TkMenuPlayerListMax, active + reserve, 0..=8)
 *   15 u8  list_max2 (g_TkMenuPlayerListMax2, total rows, 0..=8)
 *   16 u8  party_mask (g_TkMenuPlayerPartyMask, active frontline count, 0..=3)
 *   17 u8  help_len (0..=128)
 *   18 u16 reserved (0)
 *   20 u32 ctrl_state (g_TkMenuMainRecord + 0x1c)
 *   24 i32 swap_from (g_TkMenuMainSwapFrom: cursor in 0x0e, first pick in 0x14)
 *   28 i32 swap_to (g_TkMenuMainSwapTo: -1 in 0x0e, cursor in 0x14)
 *   32 u8[8] players (g_TkMenuPlayers, 0xff unused)
 *   40 u8[8] member_flags (ply_save + 0x2c per row: bit 0 join, bit 2 fix, bit 4 joined)
 *   48 u8[16] reserved (0)
 *   64 u8[128] help (g_TkMenuHelpMessage raw game-encoded bytes, zero-padded)
 */
int32_t ffxu_formation_state(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
