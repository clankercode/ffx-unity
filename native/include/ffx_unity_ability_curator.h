#ifndef FFX_UNITY_ABILITY_CURATOR_H
#define FFX_UNITY_ABILITY_CURATOR_H

/* Included by ffx_unity.h. Ability Curator rules, typed frame-boundary edit and
 * kept-unlearned set (native/ffx-unity-core/src/ability_curator.rs, lane B431).
 * Changes only the learned-command bits of the running game's save block
 * (MsSetSaveCommand); never writes .dat files on disk.
 *
 * Read-only JSON query of a section: "selection" (Triangle > Abilities and the
 * command under its cursor, with the rules' answer for that row),
 * "character:N" (N in 0..6: that party member's four Abilities-page tabs and
 * the unlearned list), "keep" (the kept-unlearned set) or "command:CHR:CMD"
 * (decimal: the rules' answer for one ability of one party member). Returns -1
 * when g is NULL or no game is loaded, -2 for an unknown section, else the
 * UTF-8 JSON byte length (written into buf when cap > length). */
int32_t ffxu_ability_curator_state(ffxu_game *g, const char *section, char *buf, uint32_t cap);

/* Validates and queues a JSON edit request ({"op":"set_ability","chr":0..6,
 * "cmd":ID,"learned":bool}) on the game thread at the next frame boundary.
 * Refused at once on invalid input, no game loaded, or ticket queue full;
 * refused on the game thread in battle, with the sphere grid open, while a
 * save is written or loaded, during a room change, in another game menu, or by
 * the rules: not a party member, not on the Abilities page, an Overdrive, a
 * starting Ronso Rage, a starting ability, the last learned ability in its tab.
 * Learning again needs a command the curator unlearned. Returns a ticket
 * (> 0), or 0 with ffxu_last_error set. */
int64_t ffxu_ability_curator_apply(ffxu_game *g, const char *request_json);

/* Answer for a ffxu_ability_curator_apply ticket: -2 while pending, -1 for an
 * unknown ticket or NULL game, else the JSON byte length written into buf when
 * cap > length. */
int32_t ffxu_ability_curator_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

/* Replaces the kept-unlearned set ({"keep":[[cmd,...] per party member]}):
 * the curator clears those bits again at a frame boundary whenever the game
 * gives them back (after a load, the sphere grid, equipping), never in battle.
 * Returns the number of commands kept, or -1 with ffxu_last_error set. */
int32_t ffxu_ability_curator_keep(ffxu_game *g, const char *keep_json);

#endif
