#ifndef FFX_UNITY_CLASSIC_H
#define FFX_UNITY_CLASSIC_H

/* Included by ffx_unity.h. Archive operations accept NULL g (before start);
 * encounter_maps uses g. Copy archive buffers before the next classic, media
 * or Flash call. Binary scalar arrays are little-endian. Buffer-only results
 * return 1 for nonempty data, otherwise 0 with a null/empty buffer.
 * JSON drains (classic_finished and textures_finished) retain the same batch
 * across size probes and insufficient buffers, advancing only after a copy.
 * Use a cache outside the game folder and Steam library. */
int32_t ffxu_classic_open(ffxu_game *g, const char *game_dir, const char *cache);
/* Why the last classic_open failed (empty after a success); usable with NULL
 * g, before start. With g, last_error reports the same text. */
int32_t ffxu_classic_open_error(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_classic_request(ffxu_game *g, const char *kind, const char *name);
/* [{kind,name,path,error}], path or error is empty. */
int32_t ffxu_classic_finished(ffxu_game *g, char *buf, uint32_t cap);
/* {ready,level,maps,levels}; when !ready, only ready is present. */
int32_t ffxu_map_exits(ffxu_game *g, int64_t map, char *buf, uint32_t cap);
/* {ready,map,groups:[{map,rate,file,level}]}; when !ready, only ready. */
int32_t ffxu_encounter_maps(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_decode_text(ffxu_game *g, const uint8_t *text, uint32_t len, const char *language, char *buf, uint32_t cap);
/* Expanded TO text for a window in the latest snapshot held by this handle.
 * UINT32_MAX selects the battle help line (empty when closed), UINT32_MAX - 1
 * the battle's one-line status window ("Stole Grenade!", else the item or ability
 * in use; empty when closed).
 * Returns -1 if the update/window does not match or text is unavailable. */
int32_t ffxu_message_text(ffxu_game *g, uint32_t update, uint32_t window, const char *language, char *buf, uint32_t cap);
/* Lane B29/B47: the message windows of the held snapshot update, as the game
 * draws them, into out (268 bytes): LE32 update, LE32 Al Bhed letters in effect
 * (bit n the nth letter known; TOConvAlbhedWord's switch applied), a byte 1
 * when the switch forced them, 3 pad bytes; then per window 0..7 (32 bytes):
 * known (its TO window record is in use), Al Bhed (g_MsgWindows[i] +0x10 is
 * 0x4000), LE16 kind, LE16 state (1 opening, 2 open, 3 closing, 4 closed),
 * LE16 anchor (g_MsgWindows[i] +0x18: 0 TL, 1 BL, 2 TR, 3 BR, 4 centre),
 * LE f32 openness (the drawn rectangle's share of the window's, 0..1),
 * LE16 pos_x and LE16 pos_y (signed, g_MsgWindows[i] +0x14/+0x16), and four
 * LE f32 rect edges (x0, y0, x1, y1 from g_Windows[i] +0x28..+0x34 in PS2
 * 512x416 screen coordinates).
 * Returns 268 (out is written when cap is at least that), or -1 when update is
 * not the held snapshot. */
int32_t ffxu_message_windows(ffxu_game *g, uint32_t update, uint8_t *out, uint32_t cap);
/* Lane B164: runtime 2D layer alpha, offset/scale transforms and UI prerender
 * flags as of update (negative: newest). Binary: "LYRS", LE32 update, LE32
 * flags (bit 0 UI prerender active, bit 1 UI suppressed outside battle, bit 2
 * active 2D layers hidden via rcbgScene +0 bit 0 / PhyreScene_resetMapObjects),
 * LE32 count; then per layer (24 bytes): LE16 scene, LE16 id, LE f32 sx, sy, tx, ty,
 * alpha (0..1). Lane B214: the buffer ends with LE32, the change counter as of
 * what was read (ffxu_layer_states_version). Returns 1 when anything was read
 * (from lane B214: at least the counter, when no 2D layers are loaded), else 0. */
int32_t ffxu_layer_states(ffxu_game *g, int64_t update, ffxu_buf *out);
/* Lane B214: how often the 2D layer states changed since the game started (the observer's
 * counter: an alpha, a transform or a UI prerender flag). Asking keeps the observer reading
 * for the next updates; a frontend calls ffxu_layer_states only after the number moved from
 * the one its last buffer ended with. */
uint32_t ffxu_layer_states_version(ffxu_game *g);
/* Encoding is selected by the original consumer: 0 Tk/GameCode, 1 Flash/UTF-8. */
int32_t ffxu_localized_text(ffxu_game *g, uint32_t index, const char *language, uint32_t encoding, char *buf, uint32_t cap);
/* A kernel id's name, encoded: id >> 12 2 an item, 3 a command, 4 and 6 a monster's ability, 8 an
 * equipment auto-ability (0x8000 + a_ability id, lane B80), 0xa a key item (lane B151). */
int32_t ffxu_kernel_name(ffxu_game *g, int64_t id, const char *language, char *buf, uint32_t cap);
/* Lane B151: a kernel id's help description (NAME_HELP string index 2) in language. Empty when unknown. */
int32_t ffxu_kernel_help(ffxu_game *g, int64_t id, const char *language, char *buf, uint32_t cap);
/* PNG bytes: face 0 for 2D, 0–5 for cube; runtime by game name. */
int32_t ffxu_classic_texture(ffxu_game *g, const char *path, int64_t face, ffxu_buf *out);
int32_t ffxu_runtime_texture(ffxu_game *g, const char *name, ffxu_buf *out);
/* Queues decoding on two worker threads and returns at once; 0 (no finished
 * result follows) when the archive is not open, kind is not "face" or
 * "runtime", a string is invalid, or no worker could start. */
int32_t ffxu_texture_request(ffxu_game *g, int64_t id, const char *kind, const char *name, int64_t face);
/* [{id,found,width,height,faces,rgba_slot}]; when absent, only id and
 * found. For each found item, fetch its slot once before the next batch.
 * Pixels are top-row-first RGBA8. faces is the source face count.
 * texture_now writes the pixels and the same JSON metadata without a slot. */
int32_t ffxu_textures_finished(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_texture_finished_pixels(ffxu_game *g, uint32_t slot, ffxu_buf *out);
int32_t ffxu_texture_now(ffxu_game *g, const char *kind, const char *name, int64_t face, ffxu_buf *pixels, char *buf, uint32_t cap);
/* {languages,events,areas:[{code,codes,title}],levels,skipped:[{map,name,reason}]}.
 * events is the total count. Each level has kind,key,id,level,code,area,
 * model_3d,model_2d,model_id,place,events. Each event has
 * name,id,map,map_index,entrances,place_index,place,script. title and place
 * are maps of language code to text; optional values may be null. */
int32_t ffxu_classic_map_catalogue(ffxu_game *g, const char *const *languages, uint32_t count, char *buf, uint32_t cap);
/* [{name,kind,motions,names:{language:name},points:[{id,kind,element,offset}]}]. */
int32_t ffxu_classic_characters(ffxu_game *g, const char *const *languages, uint32_t count, char *buf, uint32_t cap);
/* [{parent,t,r,s}], parent -1 for a root. */
int32_t ffxu_classic_character_skeleton(ffxu_game *g, const char *name, char *buf, uint32_t cap);
/* Four LE32 words per developer save: number, map, entrance, scenario. */
int32_t ffxu_classic_dev_saves(ffxu_game *g, ffxu_buf *out);
/* [{id,name,bank,sample}]. */
int32_t ffxu_classic_sounds(ffxu_game *g, const char *kind, const char *language, char *buf, uint32_t cap);
/* [path,...] sorted. */
int32_t ffxu_classic_list(ffxu_game *g, const char *needle, char *buf, uint32_t cap);
/* {found,rate,channels,loop_begin,loop_end}; frame indices, -1 if no loop.
 * If absent only found; PCM is interleaved signed LE16. */
int32_t ffxu_classic_sound_pcm(ffxu_game *g, const char *bank, int64_t sample, ffxu_buf *pcm, char *buf, uint32_t cap);
/* {model,textures:[{id,samplers,parts}]}; parts relative to model. */
int32_t ffxu_classic_texture_uses(ffxu_game *g, const char *level, char *buf, uint32_t cap);
/* {level,key,events:[{name,map,mapIndex,mapFile,script}],mapFiles}.
 * script: {cameraWorker,entrances,workers}; mapFiles maps archive paths to
 * {sections,walkMeshes,cameras}. A walk mesh has page,version,scale,
 * vertices (flat xyz in field space), triangles (seven words per triangle:
 * three vertex indices, three neighbour indices, flags). */
int32_t ffxu_classic_map_game_data(ffxu_game *g, const char *level, char *buf, uint32_t cap);
/* Lane B64: every catalogue field map's script exits in one pass: {"maps":{"70":[...],...}}. */
int32_t ffxu_classic_all_map_exits(ffxu_game *g, char *buf, uint32_t cap);
int32_t ffxu_classic_texture_is_cube(ffxu_game *g, const char *path);
/* [name,...], selected switches. */
int32_t ffxu_classic_effect_switches(ffxu_game *g, const char *effect, const char *const *names, uint32_t count, char *buf, uint32_t cap);
int32_t ffxu_grid_node_name(ffxu_game *g, int64_t kind, const char *language, char *buf, uint32_t cap);
int32_t ffxu_place_name(ffxu_game *g, int64_t index, const char *language, char *buf, uint32_t cap);
/* JPEG from the installed game, selected with the recorded position and place. */
int32_t ffxu_save_picture(uint32_t place, float x, float y, float z, int32_t japanese, ffxu_buf *out);
int32_t ffxu_weapon_name(ffxu_game *g, int64_t record, const char *language, char *buf, uint32_t cap);
/* Lane B107: a piece of gear's 3D model id (0x4000 | n, weapon or armour) from
 * w_name.bin (+0x38 + 2 * character) for the same record key as ffxu_weapon_name; 0 if unknown. */
int32_t ffxu_weapon_model(ffxu_game *g, int64_t record);
/* Lane B121: an item's 2D menu icon index (sheet 0x3dc0, menu_us/d3d11/icon.dds.phyre) from
 * item.bin byte +0x14 for item ids 0x2000..0x2fff; -1 when unknown or not an item. */
int32_t ffxu_item_icon(ffxu_game *g, int64_t id);
/* Lane B145: one motion clip of a character (e.g. "c001", 0x109e) as plain floats
 * (u32 frames, u32 bones, f32 fps, then frames*bones*10 floats: t[3], r[4], s[3]);
 * 0 and empty buf when closed, unknown or missing. */
int32_t ffxu_classic_motion_clip(const char *name, uint32_t motion, ffxu_buf *out);
/* The same of a character `model` borrows its motions from ("n175", "k004", 0x1001), a pose for each bone of
 * model in its own order, by the channel map of its .chr; a bone no channel moves keeps its rest pose.
 * 0 and empty buf also when model borrows nothing of owner's. */
int32_t ffxu_classic_motion_clip_for(const char *model, const char *owner, uint32_t motion, ffxu_buf *out);
/* Lane B252: a model's battle idle motion number (e.g. "c001" 0x109e, "s002" 0x1001) from its
 * .chr system motion table (header 0x40, slot 1 at +0x20); -1 when closed, unknown or none. */
int32_t ffxu_classic_battle_idle(const char *name);
/* Lane B252: each model's base element (the element a rigid part's vertices are in) from a .chr's
 * model table, the first cap written to out; returns the model count, -1 when closed/unknown/unreadable. */
int32_t ffxu_classic_model_bases(const char *name, uint16_t *out, int32_t cap);
/* Lane B208: per-strand cloth parameters from a character's PS2 .chr file
 * ([{model,strand,gravity,damping,fixedPts,totalPts,anchors,collisions,maxRods,minRods,fixRods}]). */
int32_t ffxu_classic_cloth_params(ffxu_game *g, const char *name, char *buf, uint32_t cap);
/* Lane B302: 1 when sibling data/FFX2_Data.vbf is available beside FFX_Data.vbf, 0 otherwise. */
int32_t ffxu_classic_has_x2_archive(void);
int32_t ffxu_loc_text(ffxu_game *g, int64_t index, const char *language, char *buf, uint32_t cap);
int32_t ffxu_loc_text_utf8(ffxu_game *g, int64_t index, const char *language, char *buf, uint32_t cap);

#endif
