#ifndef FFX_UNITY_TEXANIM_H
#define FFX_UNITY_TEXANIM_H

/* Included by ffx_unity.h. Lane B19 (room-animations): the frame each of the
 * map's texture animations shows. Reads only.
 *
 * The game's animations of more than one frame as of update's boundary (the
 * snapshot the caller draws; negative: the newest), in its own order:
 * "TXAN", an LE32 update, an LE32 count, then per animation an LE32 frame
 * shown, an LE32 frame count, a byte that is 1 while the animation steps on
 * its own timer (0: the field code sets its frame), a byte with the name's
 * length and the name (a material's m_texAnimID). The last four updates are
 * kept; one no longer or not yet kept is answered with the nearest, and the
 * encoding's own update says which.
 * Returns 1, or 0 with an empty buffer when the room has none or out is NULL.
 * The game is read at its update boundaries only while this is called (and
 * for 90 updates after); the first call in a room, with nothing kept yet,
 * reads the game as it is at the call. The result has its own storage: it
 * stays valid until the next call of this function. */
int32_t ffxu_texture_animations(ffxu_game *g, int64_t update, ffxu_buf *out);

/* Lane B324 (cid-tears): per-character texture animation overlay layers
 * (CHR_TEXTURE_ANIMATION and CHR_TEXTURE_ANIMATION_UV).
 *
 * "CTXA", an LE32 update, an LE32 record count, then per active Mat_CTA
 * target: LE16 actor slot, LE16 mesh index, LE16 material index, u8 flags
 * (bit 0: UV-scroll mode), u8 layer count (1..=6), followed by layer_count
 * 20-byte entries (LE16 texture index in the character's .ahwin32 list,
 * LE16 pad, f32 tx, f32 ty, f32 sx, f32 sy). */
int32_t ffxu_char_texture_animations(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
