/* Lane B138 (kernel-text-editor): the editors on the shared editor backend (kernel tables, text,
 * and the Lua reads) through one JSON request: {"op": "kernel.tables" | "kernel.rows" |
 * "kernel.record" | "kernel.save" | "kernel.revert" | "kernel.revert_table" | "kernel.values" |
 * "text.documents" | "text.document" | "text.search" | "text.save" | "text.revert" | "text.line" |
 * "mod.files" | "mod.revert_all", ...}. Returns the answer's length (retry with a larger buf when
 * it is cap or more) or -1 with the error text in buf. mods_dir may be NULL for the read-only ops. */
#ifndef FFX_UNITY_EDITORS_H
#define FFX_UNITY_EDITORS_H

int32_t ffxu_editor_call(const char *game_dir, const char *mods_dir, const char *language, const char *request_json, char *buf, uint32_t cap);

#endif
