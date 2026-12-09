/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B150, party-picker): read-only state of the game's character
 * selects in the Triangle menu: the main menu's member select (TkMenuCtrlMain
 * states 6/7), the Items/Abilities target window (MenuItem_TargetWindowCtrl,
 * 0x0186a39c) and the member pages (Abilities, Equipment, Status, Overdrive).
 * The game moves every cursor through its normal inputs; FFXU reads only. */
#ifndef FFX_UNITY_PARTY_PICKER_H
#define FFX_UNITY_PARTY_PICKER_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* ffxu_party_picker_state (lane B150): copies the newest update's record
 * ("FXPP", version 2, 96 bytes, little-endian) into out (cap >= 96) while a
 * character select or member page is up, returning 96; 0 without a game,
 * without enough room, or while none is up.
 *
 * Layout (96 bytes, little-endian):
 *    0 u32 magic "FXPP"        4 u16 version (2)        6 u16 bytes (96)
 *    8 u32 update
 *   12 u8  mode: 0 none (prefetch rows while plain main menu is up),
 *               1 member select (main menu states 6/7), 2 target window,
 *               3 member page (L1/R1 switch the member)
 *   13 u8  flags: 0x01 input ready (state 7 / window state 5 / a page),
 *                 0x02 single target (the window has a cursor), 0x04 aeons
 *   14 u8  rows drawn (g_TkMenuPlayerListMax2 in the select; else the
 *          selectable count)
 *   15 u8  selectable rows from the top (TkMenuGetPlayerListMax())
 *   16 u8  party_mask (g_TkMenuPlayerPartyMask, the active three)
 *   17 i8  cursor row (-1 none)
 *   18 u16 option (the main menu option being opened, its menu id)
 *   20 u32 ctrl_state (main menu +0x1c, or the window's +0x28)
 *   24 u16 target_mask (0x0186a3a4: rows the window draws in colour)
 *   26 u16 reserved (0)
 *   28 u8[8]  players (g_TkMenuPlayers, 0xff unused)
 *   36 u8[8]  member_flags (ply_save + 0x2c: bit 0 join, bit 2 fix, bit 4 joined)
 *   44 u16[8] models (PLAYER_MODELS[character], 0x00c423a0)
 *   60 u32 reserved (0)
 *   64 u16[8] weapon_models (g_Equipment[ply_save + 0x2d] + 0xc; 0x4000|n or 0)
 *   80 u16[8] armour_models (g_Equipment[ply_save + 0x2e] + 0xc; 0x4000|n or 0)
 */
int32_t ffxu_party_picker_state(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
