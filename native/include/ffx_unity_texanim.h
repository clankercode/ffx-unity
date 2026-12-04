#ifndef FFX_UNITY_TEXANIM_H
#define FFX_UNITY_TEXANIM_H

/* Included by ffx_unity.h. Lane B19 (room-animations): the frame each of the
 * map's texture animations shows. Reads only.
 *
 * The game's animations of more than one frame, as of the newest update's
 * boundary, in its own order: "TXAN", an LE32 update, an LE32 count, then per
 * animation an LE32 frame shown, an LE32 frame count, a byte that is 1 while
 * the animation steps on its own timer (0: the field code sets its frame),
 * a byte with the name's length and the name (a material's m_texAnimID).
 * Returns 1, or 0 with an empty buffer when the room has none or out is NULL.
 * The game is read only while this is called (and for 90 updates after), so
 * the first answer comes an update after the first call. Copy the result
 * before the next buffer call. */
int32_t ffxu_texture_animations(ffxu_game *g, ffxu_buf *out);

#endif
