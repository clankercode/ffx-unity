#ifndef FFX_UNITY_BATTLE_H
#define FFX_UNITY_BATTLE_H

/* Included by ffx_unity.h. The battle UI's data that the game-state API's
 * snapshot does not carry, read at each update's boundary on the game thread.
 *
 * ffxu_battle_view: held bytes (copy before the next call), little-endian:
 *   header (48 bytes)
 *      0 u32 magic "FXBV"        4 u16 version (1)       6 u16 header bytes
 *      8 u32 update             12 u8 in battle         13 u8 preview set
 *     14 u8 preview actor       15 u8 preview CTB rank  16 u32 preview targets
 *     20 u16 preview command    22 u8 acting actor      23 u8 game's CTB window hidden
 *     24 u32 acting targets     28 u16 acting command   30 u8 battlers B
 *     31 u8 turns per list T    32 u16 overkills        36 u32 overkill AP bonus
 *     40 u8 battler bytes (56)  41 u8 characters C      44 u32 CTB window's marked actors
 *   B battlers (56 bytes)
 *      0 u8 index (0..0x13 party and aeons, 0x14.. monsters)
 *      1 u8 flags: 1 in the order, 2 KO, 4 haste, 8 slow, 0x10 shown, 0x20 stone
 *      2 u8 CTB icon kind        3 u8 CTB icon number (the game's A, B, C)
 *      4 u16 id                  6 i16 field character slot (snapshot Actor.slot)
 *      8 u8 CTB                  9 u8 name bytes        10 u8 ticks per action rank
 *     12 u8[40] name, the game's encoding (ffxu_decode_text)
 *   T turns as they stand, then T with the menu command applied (4 bytes):
 *      0 u8 actor (0xff none)    2 u16 CTB then (ticks to the turn)
 *   C characters (12 bytes)
 *      0 i32 AP the sphere level takes   4 u32 AP toward it
 *      8 u8 levels available             9 u8 levels spent
 * Actors are 0xff and commands 0xffff when there is none.
 * Returns 1 with bytes, 0 without a game. */
int32_t ffxu_battle_view(ffxu_game *g, ffxu_buf *out);
/* A battler's name in the game's encoding, NUL-terminated (not UTF-8: decode
 * with ffxu_decode_text). Returns its byte length, 0 for none. */
int32_t ffxu_battler_name(ffxu_game *g, int32_t index, char *buf, uint32_t cap);

#endif
