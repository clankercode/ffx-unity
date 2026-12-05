#ifndef FFX_UNITY_HEADING_H
#define FFX_UNITY_HEADING_H

/* Included by ffx_unity.h. Lane B39 (first-person-turn): the player character
 * turned, standing, to a heading FFXU's first-person camera asks for.
 *
 * ffxu_set_player_heading: on != 0 asks for the player's direction `radians`
 * (the game's own, as Ch_SetDir takes it; the facing +0x158 then turns towards
 * it at the game's own rate), on == 0 for none. An ask holds 0.5 s unless made
 * again. At each frame boundary the game thread writes the direction (+0x168)
 * only while the player exists, has the control (the script context's control
 * bit, no battle), stands (speed 0), no stick or d-pad level is up and no fixed
 * direction is set. Returns 1, or 0 without a
 * game.
 *
 * ffxu_player_heading_state: four uint32s into out (cap >= 4): the writes so
 * far, the last boundary's reason for none (0 wrote, 1 not asked, 2 no player,
 * 3 no control, 4 moving, 5 steering, 6 fixed direction, 7 already there), and
 * the player's facing and direction then (float bits). Returns 4, or 0. */
int32_t ffxu_set_player_heading(ffxu_game *g, int32_t on, float radians);
int32_t ffxu_player_heading_state(ffxu_game *g, uint32_t *out, uint32_t cap);

#endif
