/* Lane B134 (enemy-editor): boot-time file mods (ffx_host::mods::setup) and live file overrides. */
#ifndef FFX_UNITY_MODS_H
#define FFX_UNITY_MODS_H

/* Call before ffxu_start. roots_json and enabled_ids_json are JSON arrays of strings (or NULL/"" for none).
 * allow_live_overlay != 0 chains dynamic live-override hooks (editor saves and Lua API v3). Returns 1 on success. */
int32_t ffxu_configure_mods(const char *roots_json, const char *enabled_ids_json, int32_t allow_live_overlay);

/* Summary of boot-time file mods and live overrides as UTF-8 JSON. */
int32_t ffxu_file_mods_summary(char *buf, uint32_t cap);

/* Registers a live file override owned by Lua mod `owner`. Returns 1 on success, negative on error. */
int32_t ffxu_mod_override_file(const char *owner, const char *archive_path, const char *host_path, char *error, uint32_t cap);

/* Clears one live file override owned by `owner`. Returns 1 if removed, 0 otherwise. */
int32_t ffxu_mod_clear_override(const char *owner, const char *archive_path);

/* Clears every live file override owned by `owner`. Returns the number removed. */
int32_t ffxu_mod_clear_owner_overrides(const char *owner);

#endif
