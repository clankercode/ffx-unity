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

/* ffxu_blitz_state (lane B154; v2 lane B180; v3 lane B362): copies the newest update's
 * record ("FXBZ", version 3, 848 bytes, little-endian) into out (cap >= 848)
 * while a match or the team menus (bltz0200, room 347) run, returning 848;
 * returns 0 without a game, without enough room, or otherwise.
 *
 * Layout (848 bytes, little-endian; variable numbers are bltz0000's):
 *    0 u32 magic "FXBZ"        4 u16 version (3)        6 u16 bytes (848)
 *    8 u32 update             12 u16 flags:
 *                                0x01 active (a match script runs)
 *                                0x02 menu (v203: a decision window is up, the clock waits)
 *                                0x04 half_end (v214)
 *                                0x08 later_match (bltz0002)
 *                                0x10 ball (the ball's position is valid)
 *                                0x20 tutorial (bltz0005: holder v69, slot base
 *                                     v80, slots 0-5, ball worker 8; no score,
 *                                     clock or menu)
 *                                0x40 setup (bltz0200, the team menus: only the
 *                                     window messages and bytes 488-779 are set)
 *                                0x80 action_menu (window 0 shows bltz0000's
 *                                     Action Commands or technique pick for a
 *                                     holder of ours; not set in bltz0002)
 *                               0x100 pass_menu (window 0 shows "Pass to:";
 *                                     pass_target is its cursor's swimmer)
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
 * v2 (lane B180):
 *  384 u8  pass_target (v169[pass_cursor] while "Pass to:" is up; 0xff none)
 *  385 i8  pass_cursor (window 0's row, -1 none)
 *  386 u8[4] pass_candidates (v169: the slots "Pass to:" lists; 0xff unknown)
 *  390 u8  tech_count (0-5)    391 u8 barred (v281[holder], clamped to 255)
 *  392 u16 yaw_mask (bit s: yaw[s] is the game's)   394 u16 reserved (0)
 *  396 f32[16] yaw (each swimmer's facing, radians: its character's +0x158
 *              through the worker's handle +0x9c; heading (cos, sin) on (x, z))
 *  460 i16 holder_hp (v42)  462 i16 pass_base (v62)  464 i16 shoot_base (v64)
 *  466 u16 reserved (0)
 *  468 {u8 id, u8 flags, i16 cost}[5] techs: the holder's equipped techniques
 *      (v6[v173[holder]*5 + k], k < v7[...]); cost = v310[id] (storage 4) plus
 *      the plain pass or shot's; flags 0x01 affordable (HP >= cost and v281
 *      below 64 to pass, 4 to shoot: what the game's menu lists), 0x02 shoot
 *      (ids 1-13, 60), 0x04 pass (ids 14-22)
 *  488 u8  marker (bltz0200 v74: the slot "Mark:" is set for; 0xff none)
 *  489 u8[3] reserved (0)
 *  492 u8[16] players (bltz0200 v85: player id per slot; names are macro
 *             dictionary 26)
 *  508 u8[16] marks (bltz0200 v23: the opponent slot each of ours marks; 255 none)
 *  524 i16[8][16] setup_stats (bltz0200 per slot: HP v60, SP v71, EN v65,
 *                 AT v63, PA v66, BL v68, SH v67, CA v69)
 *  780 u8[8] window_msg (the message each window shows; 0xff none)
 * lane B283 (auto Tech Copy, this run's counts; while it is off and unwatched
 * they stay 0, last_player 0xff):
 *  788 u16 chances (Tech Copy windows opened: v144 0 -> 1)
 *  790 u16 presses (windows FFXU pressed Confirm in, second half only)
 *  792 u16 copied (a candidate's learned bit for the technique came on: v97/v98)
 *  794 u16 missed (a press that taught no one, or a first-half press)
 *  796 u8  last_tech (the last result's technique id, dictionary 27; 0 none)
 *  797 u8  last_player (the last copy's learner, dictionary 26; 0xff none or a miss)
 *  798 u8  state (0x01 window open, 0x02 FFXU holds Confirm, 0x04 auto Tech Copy on)
 *  799 u8  phase (v219: 1 the window's first half, 2 its second, 3 over)
 * v3 (lane B362):
 *  800 u8[16] status (0x01 asleep: v95[s] > 0, the sleep techs' tick countdown, which
 *                   the game's own minimap and its control check read)
 *  816 u16[16] sleep (v95[s]: the ticks left asleep, 800 when put to sleep, 0 awake)
 */
int32_t ffxu_blitz_state(ffxu_game *g, uint8_t *out, uint32_t cap);

/* ffxu_blitz_scorers (lane B384): copies the newest update's competition top-scorers
 * record ("FXBS", version 1, 96 bytes, little-endian) into out (cap >= 96) while a
 * Spira League or Yevon Cup tournament match or team setup runs, returning 96;
 * returns 0 outside a league/tournament (exhibition, tutorial, Luca story match, main
 * stadium menu, or outside blitz), without a game, or without enough room.
 *
 * Layout (96 bytes, little-endian):
 *    0 u32 magic "FXBS"        4 u16 version (1)        6 u16 bytes (96)
 *    8 u32 update             12 u8  competition (0 none, 1 league, 2 tournament)
 *   13 u8  round (1..10 league, 1..3 tournament)
 *   14 u8  flags (0x01 in_match, 0x02 in_setup, 0x04 half_time, 0x08 live_goals)
 *   15 u8  count (0..10 ranked rows with goals > 0)
 *   16 {u8 player, u8 team, u8 rank, u8 flags, u16 goals, u16 match_goals}[10]
 *      player: 0..59 (macro dict 26); team: 0..5 (macro dict 27 entry 70+team,
 *      5 = Besaid Aurochs) or 0xff (free agent, dict 27 entry 76); flags: 0x01 ours.
 */
int32_t ffxu_blitz_scorers(ffxu_game *g, uint8_t *out, uint32_t cap);

/* ffxu_blitz_competition_scorers (API 25): reads the save's Spira League or
 * Yevon Cup top scorers on demand into out ("FXBS" v1, 96 bytes), including on
 * the main stadium menu and on the field whenever a post-Luca save is loaded.
 * comp: 0 auto, 1 league, 2 tournament. Live in-match GOAL_LOG entries are
 * added only while a match/half-time runs for the same competition. Returns 96
 * on success, or 0 without a game, pre-Luca, no active competition, or short cap. */
int32_t ffxu_blitz_competition_scorers(ffxu_game *g, uint32_t comp, uint8_t *out, uint32_t cap);

/* ffxu_blitz_tech_menu (lane B389): copies the newest update's Set Techs menu
 * record ("FXBT", version 1, 172 bytes, little-endian) into out (cap >= 172)
 * while bltz0200's Set Techs screens run, returning 172; returns 0 outside
 * Set Techs, without a game, or without enough room.
 *
 * Layout (172 bytes, little-endian; variable numbers are bltz0200's):
 *    0 u32 magic "FXBT"        4 u16 version (1)        6 u16 bytes (172)
 *    8 u32 update             12 u8  flags (0x01 active, 0x02 grid_open msg 33/34,
 *                                           0x04 slots_open msg 22..26, 0x08 page2)
 *   13 u8  slot (v74: 0..5, 0xff none)
 *   14 u8  player (v85[slot]: 0..59, 0xff none)
 *   15 u8  edit_slot (v75: 0..4, 0xff none)
 *   16 u8  page (0 = techs 1..30, 1 = techs 31..60)
 *   17 u8  slot_count (v16[player]: 0..5)
 *   18 i8  cursor (window 4 choice row 0..31, -1 none)
 *   19 u8  reserved (0)
 *   20 i16 base_hp (v60[slot])
 *   22 i16 current_hp (v61[slot]: base_hp minus equipped passive tech costs)
 *   24 u8[3] key_techs (v118[player*3 + 0..3]: 1..60, 0 none)
 *   27 u8[5] equipped (v15[player*5 + 0..5]: 1..60, 0 empty)
 *   32 u32 learned_p1 (v10[player]: bit id for tech 1..30)
 *   36 u32 learned_p2 (v11[player]: bit id-30 for tech 31..60)
 *   40 u32 uncovered_p1 (v86[slot]: bit id for tech 1..30)
 *   44 u32 uncovered_p2 (v87[slot]: bit id-30 for tech 31..60)
 *   48 i16[61] tech_costs (v120[0..60]: HP cost per technique)
 *  170 u16 reserved (0)
 */
int32_t ffxu_blitz_tech_menu(ffxu_game *g, uint8_t *out, uint32_t cap);

/* ffxu_blitz_name (lane B180; team names 70..76 lane B384): entry `entry` of the
 * game's macro dictionary `dict` (26 the blitzball players, 27 the techniques 0..60
 * and team names 70..75 plus "Free" 76), read once at an update boundary of a match
 * or the team menus (again when the game loads another dictionary; API 25: a miss
 * asks the game thread to read them at its next boundary, also outside a match), as
 * the game's encoded text: copied with a closing 0 into buf when cap exceeds its length.
 * Returns the length; 0 when not read or out of range; -1 without a game. */
int32_t ffxu_blitz_name(ffxu_game *g, uint32_t dict, uint32_t entry, uint8_t *buf, uint32_t cap);

/* ffxu_set_blitz_auto_techcopy (lane B283): 1 on, 0 off (the default). With it
 * on, FFXU presses the game's Confirm (the C key in the keyboard state the game
 * polls, as a player's press arrives) while a Tech Copy window is in its second
 * half (bltz0000 v144 == 1 and v219 == 2; bltz0002 v142/v217), until the game
 * takes the press. The game's script still picks the learner and rolls the
 * copy; FFXU writes no guest memory. Off reads nothing and presses nothing.
 * Safe with NULL g and at any time. */
void ffxu_set_blitz_auto_techcopy(ffxu_game *g, int32_t enabled);
int32_t ffxu_blitz_auto_techcopy(void);
/* ffxu_set_blitz_techcopy_watch (lane B283, developer runs): 1 counts the
 * windows and results (record bytes 788..800) with auto Tech Copy off too,
 * read-only and pressing nothing; 0 (the default) reads nothing while off. */
void ffxu_set_blitz_techcopy_watch(ffxu_game *g, int32_t watch);

#ifdef __cplusplus
}
#endif

#endif
