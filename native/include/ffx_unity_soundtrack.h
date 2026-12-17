#ifndef FFX_UNITY_SOUNDTRACK_H
#define FFX_UNITY_SOUNDTRACK_H

/* Included by ffx_unity.h. The save's Arranged/Original soundtrack setting and its frame-boundary switch
 * (native/ffx-unity-core/src/soundtrack.rs, lane B517). The value is g_SaveData+0x5ec `soundtrack_type`
 * (0 arranged, 1 original), as the game's own config menu keeps it. */

/* Read-only JSON state: {"value":0|1,"available":bool,"reason":null|"..."}. Returns -1 when g is NULL or no
 * game is running, else the UTF-8 JSON byte length (written into buf when cap > length). */
int32_t ffxu_soundtrack_state(ffxu_game *g, char *buf, uint32_t cap);

/* Queues the switch (original nonzero: Original, 0: Arranged) on the game thread at the next frame boundary:
 * writes the exact save byte and calls iMusicRefreshBgmType (0x008cc170) once, the game's config menu's way.
 * The music playing restarts on the other bank (the game's switch stops and restarts it). Refused at once (0
 * with ffxu_last_error set) with no game, on the title screen, while loading, or during a movie; allowed in the
 * field, in battle and with the Esc menu open. Returns a ticket (> 0), or 0. */
int64_t ffxu_soundtrack_apply(ffxu_game *g, int32_t original);

/* Answer for a ffxu_soundtrack_apply ticket: -2 while pending, -1 for an unknown ticket or NULL game, else
 * the JSON byte length written into buf when cap > length: {"ok":true,"save_byte":0|1} or
 * {"ok":false,"save_byte":-1,"error":"..."}. */
int32_t ffxu_soundtrack_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

/* The music bank the game's last soundtrack switch asked FMOD for (MUSIC_SWITCH_BGM, command 0x2e):
 * 0 arranged, 1 original, -1 none yet. */
int32_t ffxu_soundtrack_bank(ffxu_game *g);

#endif
