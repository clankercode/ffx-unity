/* Lane B134 (enemy-editor): Enemies and Formations editor C ABI (UTF-8 JSON payloads). */
#ifndef FFX_UNITY_ENEMY_EDITOR_H
#define FFX_UNITY_ENEMY_EDITOR_H

int32_t ffxu_editor_monsters_list(const char *game_dir, const char *mods_dir, const char *language, char *buf, uint32_t cap);
int32_t ffxu_editor_monster_get(const char *game_dir, const char *mods_dir, const char *language, uint32_t monster_id, char *buf, uint32_t cap);
int32_t ffxu_editor_monster_save(const char *game_dir, const char *mods_dir, const char *language, uint32_t monster_id, const char *changes_json, char *buf, uint32_t cap);
int32_t ffxu_editor_monster_revert(const char *game_dir, const char *mods_dir, const char *language, uint32_t monster_id, char *buf, uint32_t cap);
int32_t ffxu_editor_mod_revert_all(const char *game_dir, const char *mods_dir, const char *language, char *buf, uint32_t cap);

int32_t ffxu_editor_fields_list(const char *game_dir, const char *mods_dir, const char *language, int32_t current_map, char *buf, uint32_t cap);
int32_t ffxu_editor_field_get(const char *game_dir, const char *mods_dir, const char *language, uint32_t field_index, char *buf, uint32_t cap);
int32_t ffxu_editor_group_save(const char *game_dir, const char *mods_dir, const char *language, const char *args_json, char *buf, uint32_t cap);
int32_t ffxu_editor_formation_save(const char *game_dir, const char *mods_dir, const char *language, const char *args_json, char *buf, uint32_t cap);
int32_t ffxu_editor_formation_revert(const char *game_dir, const char *mods_dir, const char *language, const char *name, char *buf, uint32_t cap);

/* Lane B506 (arena-helper): the Monster Arena keeper screens' area names bound
 * to capture rows (UTF-8 JSON: {"title", "labels": [{"text_idx", "name",
 * "rosters"}...]}). */
int32_t ffxu_editor_arena_help(const char *game_dir, const char *mods_dir, const char *language, char *buf, uint32_t cap);

#endif
