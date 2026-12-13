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

#endif
