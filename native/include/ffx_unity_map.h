#ifndef FFX_UNITY_MAP_H
#define FFX_UNITY_MAP_H

/* Included by ffx_unity.h. Lane B12 (map): what the minimap and the room map
 * read from the game besides the state API. Reads only. */

/* The current place's index for ffxu_place_name, as the game's own save
 * screen names it (AtelGetSaveDic: the forced place when one is set, else the
 * running script's). It can change inside one room. -1 before the game runs. */
int32_t ffxu_save_place(ffxu_game *g);
/* Lane B163: the near plane the game camera projects with (g_PhyreScene's
 * camera +0xb8; 1 in the field rooms seen). -1 before the game runs or when
 * the value is not finite, not above 0 or not below 1e4. */
float ffxu_camera_near(ffxu_game *g);

#endif
