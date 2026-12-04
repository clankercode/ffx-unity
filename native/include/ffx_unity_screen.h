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
 * opacity (+8, f32 bits), the battle status byte (0x0112a8e0), the battle
 * request byte g_BtlExe (0x0112a8e2; 1 the encounter roll or FFXU asked, 2 a
 * script asked), g_PauseOn, the
 * effect's render target width and height (+0x6c, +0x70), the piece count; then per piece its two halves (the first textured with the
 * captured frame, the second lit), each: the vertex count (LE32; 6 or 8), the
 * matrix (16 f32, +0x60), and for 8 slots the positions (3 f32), then 8 UVs (2
 * f32), then 8 colours (4 f32); unused slots zero. The last four updates are
 * kept, answered as ffxu_dream_filter's. Returns 1, or 0 with an empty buffer
 * before the first update or when out is NULL. The result stays valid until the
 * next call of this function. */
int32_t ffxu_battle_shatter(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
