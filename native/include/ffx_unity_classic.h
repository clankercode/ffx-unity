#ifndef FFX_UNITY_CLASSIC_H
#define FFX_UNITY_CLASSIC_H

/* Included by ffx_unity.h. Implemented by native-import. */
int32_t ffxu_classic_open(ffxu_game *g, const char *game_dir, const char *cache);
int32_t ffxu_classic_request(ffxu_game *g, const char *kind, const char *name);
int32_t ffxu_classic_finished(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_map_exits(ffxu_game *g, int64_t map, char *buf, uint32_t cap);
int32_t ffxu_esc_button(ffxu_game *g, int64_t page, int64_t index);
int32_t ffxu_esc_popup_answer(ffxu_game *g, int32_t yes);
int32_t ffxu_esc_state(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_encounter_maps(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_decode_text(ffxu_game *g, const uint8_t *text, uint32_t len, const char *language, char *buf, uint32_t cap);
int32_t ffxu_kernel_name(ffxu_game *g, int64_t id, const char *language, char *buf, uint32_t cap);
int32_t ffxu_classic_texture(ffxu_game *g, const char *path, int64_t face, ffxu_buf *out);
int32_t ffxu_runtime_texture(ffxu_game *g, const char *name, ffxu_buf *out);
int32_t ffxu_texture_request(ffxu_game *g, int64_t id, const char *kind, const char *name, int64_t face);
int32_t ffxu_textures_finished(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_texture_now(ffxu_game *g, const char *kind, const char *name, int64_t face, ffxu_buf *pixels, char *buf, uint32_t cap);
int32_t ffxu_classic_map_catalogue(ffxu_game *g, const char *const *languages, uint32_t count, char *buf, uint32_t cap);
int32_t ffxu_classic_characters(ffxu_game *g, const char *const *languages, uint32_t count, char *buf, uint32_t cap);
int32_t ffxu_classic_character_skeleton(ffxu_game *g, const char *name, char *buf, uint32_t cap);
int32_t ffxu_classic_dev_saves(ffxu_game *g, ffxu_buf *out);
int32_t ffxu_classic_sounds(ffxu_game *g, const char *kind, const char *language, char *buf, uint32_t cap);
int32_t ffxu_classic_list(ffxu_game *g, const char *needle, char *buf, uint32_t cap);
int32_t ffxu_classic_sound_pcm(ffxu_game *g, const char *bank, int64_t sample, ffxu_buf *pcm, char *buf, uint32_t cap);
int32_t ffxu_classic_texture_uses(ffxu_game *g, const char *level, char *buf, uint32_t cap);
int32_t ffxu_classic_map_game_data(ffxu_game *g, const char *level, char *buf, uint32_t cap);
int32_t ffxu_classic_texture_is_cube(ffxu_game *g, const char *path);
int32_t ffxu_classic_effect_switches(ffxu_game *g, const char *effect, const char *const *names, uint32_t count, char *buf, uint32_t cap);
int32_t ffxu_grid_node_name(ffxu_game *g, int64_t kind, const char *language, char *buf, uint32_t cap);
int32_t ffxu_place_name(ffxu_game *g, int64_t index, const char *language, char *buf, uint32_t cap);
int32_t ffxu_weapon_name(ffxu_game *g, int64_t record, const char *language, char *buf, uint32_t cap);
int32_t ffxu_loc_text(ffxu_game *g, int64_t index, const char *language, char *buf, uint32_t cap);
int32_t ffxu_loc_text_utf8(ffxu_game *g, int64_t index, const char *language, char *buf, uint32_t cap);

#endif
