#ifndef FFX_UNITY_PARTS_H
#define FFX_UNITY_PARTS_H

/* Included by ffx_unity.h. Lane B22 (baaj-models): the parts (models) of each
 * character the game hides (Ch_ModelSetHide: byte +0x18 of each 0x38-byte
 * model record, which the state API's ActorModel does not carry). Reads only.
 *
 * The characters with a hidden part as of update's boundary (the snapshot the
 * caller draws; negative: the newest): "PRTH", an LE32 update, an LE32 count,
 * then per character an LE16 slot, a byte with its model count, a pad byte and
 * an LE64 mask of its hidden models (bit i: model i, whose mesh segments carry
 * model id i). A character with nothing hidden is left out. The last four
 * updates are kept; one no longer or not yet kept is answered with the
 * nearest, and the encoding's own update says which.
 * Returns 1, or 0 with an empty buffer when nothing is hidden or out is NULL.
 * The result has its own storage: it stays valid until the next call of this
 * function. */
int32_t ffxu_hidden_parts(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
