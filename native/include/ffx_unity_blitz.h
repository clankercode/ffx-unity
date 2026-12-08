/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B154, blitz-ui): read-only state of a blitzball match.
 *
 * A match is one Atel event script (bltz0000 in room 62; bltz0002 for later
 * matches; bltz0005 the Luca tutorial in room 355). Its state is the script's variables, read through the event's own
 * variable table (storage 6 of ctrl work 0's script block, the score from the
 * save), and the swimmers' and the ball's worker positions. Read once per game
 * update while g_AtelEventBltzFlag (0x01327100) is set and the event is a
 * match; nothing is read otherwise. FFXU never writes any of it. */
#ifndef FFX_UNITY_BLITZ_H
#define FFX_UNITY_BLITZ_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* ffxu_blitz_state (lane B154): copies the newest update's match record
 * ("FXBZ", version 1, 384 bytes, little-endian) into out (cap >= 384) while a
 * match runs, returning 384; returns 0 without a game, without enough room, or
 * while no match runs.
 *
 * Layout (384 bytes, little-endian; variable numbers are bltz0000's):
 *    0 u32 magic "FXBZ"        4 u16 version (1)        6 u16 bytes (384)
 *    8 u32 update             12 u16 flags:
 *                                0x01 active (a match script runs)
 *                                0x02 menu (v203: a decision window is up, the clock waits)
 *                                0x04 half_end (v214)
 *                                0x08 later_match (bltz0002)
 *                                0x10 ball (the ball's position is valid)
 *                                0x20 tutorial (bltz0005: holder v69, slot base
 *                                     v80, slots 0-5, ball worker 8; no score,
 *                                     clock or menu)
 *   14 u8  holder (v166: slot 0-7 the player's team, 8-15 the opponents; 0xff unknown)
 *   15 u8  slot_base (v175: worker of slot 0)
 *   16 u8  score_a (v11, the player's team)   17 u8 score_b (v12)
 *   18 u8  movement (v215: 0 Auto, 1 Manual A, 2 Manual B)
 *   19 u8  met (v191: opponents met by the holder)
 *   20 i32 clock (v52, ticks; 600 a displayed minute)
 *   24 i32 half_length (v53, ticks)
 *   28 i8  breakthrough (v257)  29 i8 action (v258: 0 Pass, 1 Shoot, 2 Dribble)
 *   30 i8  pass_to (v259)       -1 for each: none
 *   31 u8  reserved (0)
 *   32 i32 aim_x (v125)  36 i32 aim_y (v126)  40 i32 keeper (v135): the shot mini-game
 *   44 u16 slot_mask (bit s: slot s has a position)   46 u16 reserved (0)
 *   48 f32[3] ball (worker 18's position; worker 8 in the tutorial)
 *   60 f32[16][3] slots (worker slot_base + s's position, game units)
 *  252 u32 reserved (0)
 *  256 i16[4][16] stats (per slot: v59, v61, v63, v69)
 */
int32_t ffxu_blitz_state(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
