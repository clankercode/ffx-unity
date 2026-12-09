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

/* Lane B167: the kinds the walk-mesh switch kinds 0x30..0x3f stand for now
 * (g_ChrIdMapTable's 16 entries, u32 each; scripts set them with
 * Native_4017_IdSetMapTable, map changes clear them). Copies 16 u32 into out
 * (cap at least 16) and returns 16, or 0 before the game runs or without room. */
int32_t ffxu_walk_kind_map(ffxu_game *g, uint32_t *out, uint32_t cap);

/* Lane B183: one active field minimap destination marker (AtelGetGuideMapActorInfo
 * with flag 0x2000 and worker +0x36 bit 11 set), in field space (y down). */
typedef struct {
    float x, y, z;
    float start_x, start_z;
    float end_x, end_z;
    uint32_t worker;
    uint32_t flags; /* bit 0: two-point line worker (types 2 and 5) */
} ffxu_map_destination;

/* Lane B183: copies active destination markers from ctrl work 0's guide-map
 * marker table into out (up to cap) and returns how many were written, or 0
 * before the game runs, without an active field event, or with none visible. */
int32_t ffxu_map_destinations(ffxu_game *g, ffxu_map_destination *out, uint32_t cap);

#endif
