#ifndef FFX_UNITY_CHEATS_H
#define FFX_UNITY_CHEATS_H

/* Included by ffx_unity.h. Vetted game-changing actions for mods and menus
 * (native/ffx-unity-core/src/cheats.rs, lane B290). The C# side decides who may
 * call them (Settings > Mods > Allow cheat mods, mod.toml cheats = true).
 *
 * Grant AP: amount AP (1..99,999,999; 0 = enough for each member's next sphere
 * level) to each party member in mask (bit 0
 * Tidus .. bit 6 Rikku), paid on the game thread at the next frame boundary
 * through the game's MsSaveAddAP, as the battle results pay AP: sphere levels
 * gained exactly as battle AP would, the step to 99 cut at 98, AP past 99
 * dropped. Refused on the game thread in battle, with a game menu or the
 * sphere grid open, during a room change, or with no game loaded. Returns a
 * ticket (> 0), or 0 with ffxu_last_error set. */
int64_t ffxu_grant_ap(ffxu_game *g, uint32_t mask, uint32_t amount);

/* -2 while pending, -1 for an unknown ticket, else the JSON's length
 * ({"ok", "error"?, "members": [{"chr", "added", "dropped", "level_before",
 * "level_after", "ap_before", "ap_after"} or {"chr", "error"}]}), written into
 * buf when it fits cap with its NUL. */
int32_t ffxu_grant_ap_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

/* Grant items: adds amount (1..99) of each item_ids[i] (0x2000..0x206f, count
 * 1..16) to the party inventory on the game thread at the next frame boundary
 * through the game's MsSaveItemUse (capped at 99 per slot, into the first free
 * slot when absent). Refused on the game thread in battle, with a game menu or
 * the sphere grid open, during a room change, while saving, or with no game
 * loaded. Returns a ticket (> 0), or 0 with ffxu_last_error set. */
int64_t ffxu_grant_items(ffxu_game *g, const uint32_t *item_ids, const uint32_t *amounts, uint32_t count);

/* -2 while pending, -1 for an unknown ticket, else the JSON's length
 * ({"ok", "error"?, "items": [{"item", "asked", "added", "dropped",
 * "count_before", "count_after"} or {"item", "error"}]}), written into buf
 * when it fits cap with its NUL. */
int32_t ffxu_grant_items_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

/* Read-only query of the save's discoverable airship destination bitmask
 * (SaveData + 0xc81 & 0x07f5: Search bits 0,2,7,8,9,10; Password bits 4,5,6).
 * Returns 0..0x07f5, or -1 when no game is loaded. */
int32_t ffxu_airship_destinations(ffxu_game *g);

/* Unlock airship destinations: sets the game's destination-found bits in
 * SaveData + 0xc81 (and matching password-deciphered bits in SaveData +
 * 0x451..0x452) on the game thread at the next frame boundary. mask must be a
 * non-empty subset of 0x07f5. Refused in battle, in non-password game menus,
 * in the sphere grid, during a room change, while saving/loading, or with no
 * game loaded. Returns a ticket (> 0), or 0 with ffxu_last_error set. */
int64_t ffxu_unlock_airship_destinations(ffxu_game *g, uint32_t mask);

/* -2 while pending, -1 for an unknown ticket, else the JSON's length
 * ({"ok", "error"?, "mask_asked", "mask_before", "mask_after", "added",
 * "already"}), written into buf when it fits cap with its NUL. */
int32_t ffxu_unlock_airship_destinations_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

/* Al Bhed primers (lane B365): read-only query of the 26 known-letter bits
 * (g_SaveData + 0x3d10, save file +0x3d50). Returns 0..0x03ffffff, or -1
 * when no game is loaded. */
int32_t ffxu_primers_known(ffxu_game *g);

/* Learn primers: on the game thread at the next frame boundary each letter
 * in mask (a non-empty subset of 0x03ffffff) not known yet is picked up as
 * the game picks a primer up (TkMsImportantSet(0xa004 + bit): the primer's
 * key item, then the letter's bit; nothing else). Refused at once with no
 * game loaded or a mask outside the 26 letters; on the game thread in
 * battle, in the sphere grid, during a room change, or while a save is
 * written or loaded. Game menus and the compilation sphere's own screen are
 * allowed. Returns a ticket (> 0), or 0 with ffxu_last_error set. */
int64_t ffxu_learn_primers(ffxu_game *g, uint32_t mask);

/* -2 while pending, -1 for an unknown ticket, else the JSON's length
 * ({"ok", "error"?, "mask_asked", "mask_before", "mask_after", "added",
 * "already"}), written into buf when it fits cap with its NUL. */
int32_t ffxu_learn_primers_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

/* Set blitzball competition goals (API 25): sets player's (0..59) saved goal
 * tally in comp (1 league, 2 tournament) to goals (0..9999) on the game thread
 * at the next frame boundary, refreshing any active blitz_scorers snapshot.
 * Refused at once with no game loaded or out-of-range arguments; on the game
 * thread in battle, in the sphere grid, during a room change, while saving or
 * loading, or before Luca blitzball unlocks. Returns a ticket (> 0), or 0. */
int64_t ffxu_set_blitz_goals(ffxu_game *g, uint32_t comp, uint32_t player, uint32_t goals);

/* -2 while pending, -1 for an unknown ticket, else the JSON's length
 * ({"ok", "error"?, "competition", "player", "goals_before", "goals_after"}),
 * written into buf when it fits cap with its NUL. */
int32_t ffxu_set_blitz_goals_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

/* Dev-only self-test seam (not exposed to Lua mods): clears only the 9 discoverable airship bits. */
int64_t ffxu_dev_clear_airship_destinations(ffxu_game *g);

#endif
