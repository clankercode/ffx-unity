#ifndef FFX_UNITY_ACTOR_HSV_H
#define FFX_UNITY_ACTOR_HSV_H

/* Included by ffx_unity.h. Lane B193 (petrify-look): per-character HSV pass
 * state (graphicEnableHSV / graphicSetHSVParam) and Petrify (stone) status
 * (BtlChr +0xdce / +0x606 bit 2 and g_EtChr +0x17 bit 0). Reads only.
 *
 * The characters recorded for update's boundary (the snapshot the caller
 * draws; negative: the newest): "AHSV", an LE32 update, an LE32 count, then
 * per slot (20 bytes):
 *   +0  LE16 slot (g_ChrArray index)
 *   +2  LE16 flags (1: HSV enabled, 2: battle stone, 4: VFX stone lock,
 *                   8: HSV valid i.e. hsv_scale.w >= 0)
 *   +4  LE32 IEEE-754 float h  (hsv_scale.x)
 *   +8  LE32 IEEE-754 float s  (hsv_scale.y, saturation offset in 1/256)
 *   +12 LE32 IEEE-754 float v  (hsv_scale.z, value offset in 1/256)
 *   +16 LE32 IEEE-754 float w  (hsv_scale.w, mix/enable >= 0)
 *
 * The last four updates are kept; one no longer or not yet kept is answered
 * with the nearest. Returns 1, or 0 with an empty buffer when none is recorded
 * or out is NULL. The result has its own storage: it stays valid until the
 * next call of this function. */
int32_t ffxu_actor_hsv(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
