/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B289, arena-ui): read-only snapshots of the Monster Arena's
 * capture counts (shared with lane B291 capture-helper) and live sa_menu
 * screens (MainMask bit 11, slot 0xb, TkMenuCtrlHelp / mon_boku). */
#ifndef FFX_UNITY_ARENA_H
#define FFX_UNITY_ARENA_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;
typedef struct ffxu_buf ffxu_buf;

/* ffxu_arena_captures (lane B289, shared with B291 capture-helper):
 * Copies the save's Monster Arena capture table ("FXAC", version 1,
 * little-endian, 1684 bytes) into `out` (`cap` >= 1684) and returns the byte
 * count written, or 0 without a game, without a valid save, or with a short
 * buffer.
 *
 * Reads the game's 139-entry monster list (`0x00c86708`, NkzGetMonsterListNum)
 * and each entry's capture count via MsGetMonsterCapture (`0x01130c9c`,
 * SaveFields.MonstersCaptured at ScriptStorage + 0x4020).
 *
 * Wire format ("FXAC" v1, little-endian, 1684 bytes):
 *   Header (16 bytes):
 *      0 u8[4] magic "FXAC"      4 u16 version (1)
 *      6 u16 flags:
 *        0x01 valid_save          0x02 arena_unlocked (EventFlags bit 0)
 *        0x04 area_conquest (b1)  0x08 species_conquest (b2)
 *        0x10 original (b3)
 *      8 u32 update             12 u16 entry_count (139)
 *     14 u8 max_captures (10)   15 u8 unlock_quest (SaveFields 0x009f)
 *
 *   Entries (offset 16..1684, 139 x 12 bytes):
 *      0 u16 index (0..138, capture slot index)
 *      2 u16 monster_id (kernel/battle monster ID, 1..318)
 *      4 u16 species_id (1001..1015 species conquest group, 1000 none)
 *      6 u16 area_id (2..14 area, 100 Original, 101 Species, 102 Area Conquest)
 *      8 u8 captured (0..10, clamped) 9 u8[3] reserved
 */
int32_t ffxu_arena_captures(ffxu_game *g, uint8_t *out, uint32_t cap);

/* ffxu_arena_state (lane B289): copies the newest update's sa_menu / Monster
 * Arena screen state ("FXAR", version 1, little-endian) into a held buffer on
 * `g` and returns 1 while slot 0xb (TkMenuCtrlHelp, MainMask bit 11) is open,
 * or 0 without a game or while shut (`*out` is cleared). Valid until the next
 * ffxu_* call on `g`.
 *
 * Wire format ("FXAR" v1, little-endian):
 *   Header (48 bytes):
 *      0 u8[4] magic "FXAR"      4 u16 version (1)
 *      6 u16 flags:
 *        0x01 open                0x02 ready
 *        0x04 busy                0x08 dialog_open
 *        0x10 arena_unlocked      0x20 is_monster_arena (sbin == 8)
 *        0x40 target_can_back     0x80 target_can_exit
 *       0x100 target_has_prev    0x200 target_has_next
 *      8 u32 update             12 u32 sbin (5 help, 8 mon_boku, 11 s_monitor)
 *     16 u32 gil                20 u32 page (ML_CURRENT)
 *     24 u32 page_count         28 i16 target_rec (-1 none)
 *     30 u16 item_count         32 u32 ctrl_state
 *     36 u32 mode               40 u8 unlock_quest
 *     41 u8 event_bits          42 u8[6] reserved
 *
 *   Items (offset 48.., item_count variable-length records):
 *      0 u16 rec_index           2 u8 kind (0 text, 3 value, 6 picture)
 *      3 u8 flags:
 *        0x01 is_target           0x02 focusable
 *        0x04 has_frame           0x08 has_digit
 *        0x10 digit_gold          0x20 from_dialog
 *        0x40 dimmed              0x80 can_exit
 *      4 i16 x                   6 i16 y
 *      8 i16 base_x (pic w)     10 i16 base_y (pic h)
 *     12 u8 digit_mode (0/1/2)  13 u8 reserved
 *     14 i16 capture_index (-1) 16 i32 digit_value (or pic_id when kind == 6)
 *     20 i16 monster_id (-1)    22 i16[8] nav (U,D,L,R,Confirm,Sq,Tr,Cancel;
 *                                             -1 none, -2 other page, >=0 rec)
 *     38 u16 text_len           40 u8[text_len] raw FFX-encoded bytes
 */
int32_t ffxu_arena_state(ffxu_game *g, ffxu_buf *out);

/* Self-checks only (`--selftest-arena`, development builds only): seeds Monster
 * Arena unlock flags and sample captures on a developer save so unlocked
 * screens can be exercised without owner saves. Compiled out of C# in release
 * builds and refused by native outside `--selftest-arena`. */
int32_t ffxu_arena_seed_for_self_check(ffxu_game *g, int32_t unlocked);

#ifdef __cplusplus
}
#endif

#endif
