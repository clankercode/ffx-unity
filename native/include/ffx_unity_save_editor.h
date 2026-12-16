#ifndef FFX_UNITY_SAVE_EDITOR_H
#define FFX_UNITY_SAVE_EDITOR_H

/* Included by ffx_unity.h. Live save-block reader and typed frame-boundary edit
 * queue (native/ffx-unity-core/src/save_editor.rs, lane B416). Edits the
 * running game's save block only; never writes .dat files on disk.
 *
 * Read-only JSON query of a section ("party", "omega", "room_flags", ...).
 * "room_flags" (lane B445) lists the running room's door, gate and lift flags:
 * the save bytes its event script tests before it moves or hides a map object.
 * Returns -1 when g is NULL or no game is loaded, -2 for an unknown section,
 * else the UTF-8 JSON byte length (written into buf when cap > length). */
int32_t ffxu_save_editor_state(ffxu_game *g, const char *section, char *buf, uint32_t cap);

/* Validates and queues a JSON edit request ({"op":"set_party_join",...},
 * {"op":"set_party_slot",...}, {"op":"set_chest_flag",...},
 * {"op":"set_room_flag","map":m,"save_offset":o,"value":v,"reload":b}) on the game thread
 * at the next frame boundary. Refused at once on invalid input, no game loaded,
 * or ticket queue full; refused on the game thread in battle, with a game menu
 * or sphere grid open, during a save/load, room change, or cutscene with the
 * menu locked. set_room_flag is refused unless map is the running room and
 * save_offset one of its listed flags (never a story byte other rooms also
 * read or write); reload re-enters the room by the
 * entrance in the save block, and when the room cannot reload (fade, dialog,
 * effect, no field control) the flag is put back and the edit fails.
 * Returns a ticket (> 0), or 0 with ffxu_last_error set. */
int64_t ffxu_save_editor_apply(ffxu_game *g, const char *request_json);

/* Answer for a ffxu_save_editor_apply ticket: -2 while pending, -1 for an
 * unknown ticket or NULL game, else the JSON byte length written into buf when
 * cap > length. */
int32_t ffxu_save_editor_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

#endif
