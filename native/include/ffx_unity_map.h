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

/* Developer room map: accepts only live open floor in the same held room. */
int32_t ffxu_map_place(ffxu_game *g, uint32_t room, int32_t triangle, float x, float z);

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

/* Lane B371 (map-fog): the field guide map's fog of war (64x64 bits = 512 bytes,
 * g_YnMapSystem -> guide (+0x4) -> fog (+0x70), non-null only on maps 0x246,
 * 0x248, 0x24e, 0x24f) and its cell transform (Guide_RevealFog:
 * cell = ((x - origin_x) / cell_size, (origin_z - z) / cell_size), clamped 0..63,
 * with origin_x = mesh[+0x90] * 10, origin_z = mesh[+0xa8] * 10, cell_size = 40).
 * Callers pass their last seen generation: when active and unchanged, bitmap_out
 * is untouched (no 512-byte copy) and changed is 0. */
typedef struct {
    uint32_t generation;    /* increments whenever active state, origin/cell or any bit changes */
    uint32_t active;        /* 1 when the current room's guide keeps fog, else 0 */
    uint32_t changed;       /* 1 when generation != last_generation (bitmap_out filled if active) */
    uint32_t revealed_bits; /* popcount of the 4096 bits (0..4096), 0 when inactive */
    float origin_x;         /* mesh[+0x90] * 10.0 */
    float origin_z;         /* mesh[+0xa8] * 10.0 */
    float cell_size;        /* 40.0 */
    uint32_t grid_size;     /* 64 */
} ffxu_map_fog_info;

/* Lane B371 (map-fog): reads the current guide's fog state into *info.
 * Copies the 512-byte bitmap into bitmap_out (cap >= 512) ONLY when active != 0
 * and generation != last_generation. Returns 1 on success (active or inactive),
 * 0 on invalid arguments or before the game runs. */
int32_t ffxu_map_fog(
    ffxu_game *g,
    uint32_t last_generation,
    ffxu_map_fog_info *info,
    uint8_t *bitmap_out,
    uint32_t bitmap_cap);

/* Lane B436 (jecht-sphere-map): one Jecht Sphere a room's event script places, from the classic archive
 * (the script is read on a thread the first time a map is asked for). The game shows a sphere only when the
 * story is past its script's own gate (1450) and its bit of the save's flags (g_SaveData + 0xc7c, u8[2];
 * the nine placed spheres use bit 0..=7 of the first byte and bit 0 of the second: 0..=8) is still clear. */
typedef struct {
    float x, y, z;     /* field space, y down */
    uint32_t bit;      /* 0..=8 */
    uint32_t taken;    /* 1: the save holds the bit */
    uint32_t shown;    /* 1: the game shows the sphere now */
} ffxu_jecht_sphere;

/* Lane B436 (jecht-sphere-map): copies up to cap spheres of room `map` into out. Returns the room's count
 * (0 or more) once its script was read (only cap rows when cap is smaller), -1 before the game runs or
 * without the archive, -2 while the room's script is still being read (ask again). */
int32_t ffxu_jecht_spheres(ffxu_game *g, uint16_t map, ffxu_jecht_sphere *out, uint32_t cap);

/* Lane B436 (jecht-sphere-map; lane B485): how many of the ten spheres the save holds (*taken: the nine placed
 * and the story's), how many there are (*total: 10), which placed ones (bit n of *mask is placed sphere n's flag,
 * n = 0..=8) and whether the story's is held (*tenth: 1 once story_progress reached 1450, the value the Spring
 * scene's own exit writes). Returns 1 on success, 0 before the game runs. */
int32_t ffxu_jecht_sphere_progress(ffxu_game *g, int32_t *taken, int32_t *total, uint32_t *mask, int32_t *tenth);

/* Lane B579 (sin-forced-paths): one event line trigger of room `map` whose script forces the player's
 * direction. An event line trigger is a worker of kind 2 with a line and no exits (the line itself is in the
 * room's game data JSON, workers[w].line); the room's event script says which way the player may pass it. */
typedef struct {
    uint32_t worker;    /* the worker's index in the room's event script */
    int32_t direction;  /* 1: to the higher floor only (a climb); 2: to the lower floor only (a drop) */
    int32_t to_x, to_z; /* where the script's first carry takes the player: x and z in thousandths of a field unit,
                         * from the line's middle (0, 0 when the script computes them): the way, when the floor lies
                         * level across the line itself */
} ffxu_forced_line;

/* Lane B579 (sin-forced-paths): copies up to cap forced lines of room `map` into out, read from the room's
 * event script in the classic archive (on a thread the first time a map is asked for). Returns the room's
 * count (0 or more; a line the reader cannot decide is not listed), -1 before the game runs or without the
 * archive, -2 while the room's script is still being read (ask again). */
int32_t ffxu_forced_lines(ffxu_game *g, uint16_t map, ffxu_forced_line *out, uint32_t cap);

#endif
