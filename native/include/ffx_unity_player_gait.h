#ifndef FFX_UNITY_PLAYER_GAIT_H
#define FFX_UNITY_PLAYER_GAIT_H

/* Included by ffx_unity.h. Lane B599 (mp-field-read): the player character's
 * own motion speed, as Ch_SetSp left it (+0x154): 0 standing, about 37.7 at a
 * full run. Returns 1 and writes it to *out while a player character exists,
 * else 0 (*out is left alone). Read-only. */
uint32_t ffxu_player_gait(ffxu_game *g, float *out);

#endif
