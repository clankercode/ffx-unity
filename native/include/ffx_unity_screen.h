#ifndef FFX_UNITY_SCREEN_H
#define FFX_UNITY_SCREEN_H

/* Included by ffx_unity.h. Lane B23 (screen-passes): the game's full-screen
 * passes. Reads only.
 *
 * The flashback ("dream") filter as of update's boundary (the snapshot the
 * caller draws; negative: the newest): every UI element graphicDrawDream
 * (0x0063df70) drew in that update, as the game laid it out (PS2 screen units,
 * 512 x 416, before the remap). "DRMF", then LE32 words: the update it is of,
 * g_DreamOn, g_DreamPhase (5: drawing), the fade (f32 bits; 1.0 draws
 * nothing), g_PauseOn, the map, how many times graphicDrawDream ran, the quad
 * count; then per quad eight f32 (x0, y0, x1, y1, u0, v0, u1, v1; v down), the
 * colour and alpha bytes the game wrote (0x80 is 1.0), a texture byte (0 none,
 * 1..3 dirt01..03, 4 Noise, 5 Vignette, 255 another) and three padding bytes.
 * The last four updates are kept; one no longer or not yet kept is answered
 * with the nearest, and the encoding's own update says which.
 * Returns 1, or 0 with an empty buffer before the first update or when out is
 * NULL. The result stays valid until the next call of this function. */
int32_t ffxu_dream_filter(ffxu_game *g, int64_t update, ffxu_buf *out);

/* The battle-entry transition (the field breaking into glass) as of update's
 * boundary (negative: the newest): what BrokenScreenEffect_render (0x006d5680)
 * drew in that update. "BRKS", then LE32 words: the update it is of, the renders
 * that drew, the frame captures (BrokenScreenEffect_captureFrame 0x006d4e20),
 * the glass set-ups (graphicBrokenScreenInitializeBlockDataWithGivenBuffer
 * 0x00639470, once per piece in the update the first piece is drawn), +5
 * (armed) and +6 (one draw per arming) before the last drawing render, its
 * opacity (+8, f32 bits), the battle status byte (0x0112a8e0), g_PauseOn, the
 * effect's render target width and height (+0x6c, +0x70), the piece count; then per piece its two halves (the first textured with the
 * captured frame, the second lit), each: the vertex count (LE32; 6 or 8), the
 * matrix (16 f32, +0x60), and for 8 slots the positions (3 f32), then 8 UVs (2
 * f32), then 8 colours (4 f32); unused slots zero. The last four updates are
 * kept, answered as ffxu_dream_filter's. Returns 1, or 0 with an empty buffer
 * before the first update or when out is NULL. The result stays valid until the
 * next call of this function. */
int32_t ffxu_battle_shatter(ffxu_game *g, int64_t update, ffxu_buf *out);

/* The story battles' entry effect (lane B512): the "swirl" `opu_encount`'s ops 12/13 draw
 * (opus_encount5_draw 0x007f8e80), as the game drew it in an update. LE32 words: "BENL" and
 * twenty-six: the update, the battle status byte, the entry part that started in the update (0 the
 * random entry, 1-3 the story one, 255 none) and its effect id, the swirl draws in the update,
 * the hold flag (the lines do not advance), the lines' colour (obj +0xc8..+0xca, signed bytes),
 * the radial line effect's colour (r, r, g over 255; a over 128), its depths (far, near over
 * 128), the lines' centre on the screen (2 f32), g_BtlReadHold, and the HD blur effect
 * (BlurEffect_update 0x006c3d40) as its last update left it: on (0 or 1), its time, its two
 * weights, its two zooms (2 f32 each). When the update drew the swirl, the 108 bytes are
 * followed by each of the 0x740 lines' nine words (f32 bits): its start (x, y), its end (x, y)
 * in the game's screen units (1.0 wide, 0.8125 high), the head, the head's step, the fade, the
 * fade's step and the fade byte. An update without a swirl draw ends after the twenty-six words
 * (0 draws). The last four updates are kept, answered as ffxu_dream_filter's.
 * Returns 1, or 0 with an empty buffer before the first update or when out is NULL. The result
 * stays valid until the next call of this function. */
int32_t ffxu_battle_entry(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
