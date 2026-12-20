#ifndef FFX_UNITY_ACTOR_HSV_H
#define FFX_UNITY_ACTOR_HSV_H

/* Included by ffx_unity.h. Lane B193 (petrify-look) + lane B326 (zombie-pulse):
 * per-character HSV pass state (graphicEnableHSV / graphicSetHSVParam), dynamic
 * shade colour tint (Ch +0x330/+0x33c/+0x348, scaled by active Ch +0x360 fade),
 * and Petrify (stone) status (BtlChr +0xdce / +0x606 bit 2 and g_EtChr +0x17 bit 0).
 * Reads only.
 *
 * The characters recorded for update's boundary (the snapshot the caller
 * draws; negative: the newest): "AHS2", an LE32 update, an LE32 count, then
 * per slot (32 bytes):
 *   +0  LE16 slot (g_ChrArray index)
 *   +2  LE16 flags (1: HSV enabled, 2: battle stone, 4: VFX stone lock,
 *                   8: HSV valid i.e. hsv_scale.w >= 0,
 *                   16: shade tint active i.e. rgb != (1, 1, 1))
 *   +4  LE32 IEEE-754 float h  (hsv_scale.x)
 *   +8  LE32 IEEE-754 float s  (hsv_scale.y, saturation offset in 1/256)
 *   +12 LE32 IEEE-754 float v  (hsv_scale.z, value offset in 1/256)
 *   +16 LE32 IEEE-754 float w  (hsv_scale.w, mix/enable >= 0)
 *   +20 LE32 IEEE-754 float r  (shade tint R, default 1.0)
 *   +24 LE32 IEEE-754 float g  (shade tint G, default 1.0)
 *   +28 LE32 IEEE-754 float b  (shade tint B, default 1.0)
 *
 * The last 32 updates are kept; one no longer or not yet kept is answered
 * with the nearest. Returns 1, or 0 with an empty buffer when none is recorded
 * or out is NULL. The result has its own storage: it stays valid until the
 * next call of this function. */
int32_t ffxu_actor_hsv(ffxu_game *g, int64_t update, ffxu_buf *out);

/* Development self-test only (lane B326): queues setting battle actor's status
 * flags (+0x606, +0xdce, +0x616) on the game main thread via
 * op_et_astatus_effect_off + MsStatusEffectCheck. Refused outside dev builds
 * or without --selftest-status-tint. */
int32_t ffxu_dev_set_battle_status(
    ffxu_game *g,
    uint32_t actor,
    uint32_t status1,
    uint32_t stone,
    uint32_t status2);

/* Lane B580 (endgame-battle-ui): queues clearing the party's eternal
 * Auto-Life on the game main thread at the next frame boundary: actor byte
 * +0x3b and the statuses-2 (+0x616) Auto-Life bit 0x200, on allies
 * 0x00..0x13 only, and only where +0x3b was set (Auto-Life from the spell,
 * gear or an auto-ability keeps its bit). The final battle's script grants
 * the eternal Auto-Life; this is how the no-auto-life mod's option removes
 * it. Refused outside a battle. Returns 1 when queued, else 0 with
 * ffxu_last_error set. */
int32_t ffxu_clear_party_eternal_autolife(ffxu_game *g);

#endif
