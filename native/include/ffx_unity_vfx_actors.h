#ifndef FFX_UNITY_VFX_ACTORS_H
#define FFX_UNITY_VFX_ACTORS_H

/* Included by ffx_unity.h. Lane B181 (battle-visuals-2): characters drawn
 * through the game's VFX pass (PhyreScene_addVFXDrawEvent kind 3 Ps2Lighting
 * or kind 5 DrawCharacter) or faded via graphicCharacterInstanceSetMeshAlpha
 * (e.g. aeon KO, dismiss and summon). Reads only.
 *
 * The characters recorded for update's boundary (the snapshot the caller
 * draws; negative: the newest): "VFXA", an LE32 update, an LE32 count, then
 * per slot an LE16 slot, an LE16 flags bitmask (1: VFX-drawn, 2: has mesh
 * alpha) and an LE32 IEEE-754 float mesh alpha. The last four updates are
 * kept; one no longer or not yet kept is answered with the nearest.
 * Returns 1, or 0 with an empty buffer when none is recorded or out is NULL.
 * The result has its own storage: it stays valid until the next call of this
 * function. */
int32_t ffxu_vfx_actor_draws(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
