#ifndef FFX_UNITY_FX_H
#define FFX_UNITY_FX_H

/* Included by ffx_unity.h. Lane R1 (fx-remaster): the game's events that
 * FFXU's recreated effects follow, and which of the captured effect draws
 * are the game's own version of them. The hooks only read the game.
 * Buffers are byte-counted and held as in the classic area: 1 when
 * nonempty, else 0; copy before the next call on g. */

/* The hooks installed, as bits: 1 the step sound, 2 the walk effect, 4 the
 * walk effect's unit, 8 the death effect. 15 once the game has started. */
uint32_t ffxu_fx_hooks(void);

/* Events since the last successful call, twelve LE32 words each:
 *   kind (1 footstep, 2 death), update, slot, id, a, b, c, d, x, y, z, serial.
 * serial: the event's number since the start, from 1; its low 16 bits are in
 * the owner words of the draws its effect makes (ffxu_fx_draw_owners).
 * update: the game update the event happened in; the snapshot showing its
 * result has update + 1. slot and id: the character's, as a snapshot's
 * Actor (slot -1 when it is none). x, y, z: float32 bits, field space.
 * Footstep: the lower foot's position; a the step sound's kind
 * (SndKickFoot's: 0 run, 1 walk, 2 and 3 swimming, 4 cloth, 5; 0xff no
 * sound), b the sound id it plays (0 none), c the character's map id word
 * (the ground under it: bits 0-6 map id, 9-10 effect, 13-14 water, 15-16
 * sound), d = Ch_IdGetEffectTable | kick << 8 | variation << 16 |
 * party << 24.
 * Death (the battle starts an actor's death effect): the character's
 * position; a the battle actor (0x14..0x1b the monsters), b the death kind
 * (2-5 the four fades, 7 shattering), c the effect's id, d its part
 * (0x29-0x2c, 0x39).
 * At most 256 events are kept between calls (the oldest are dropped). */
int32_t ffxu_fx_events(ffxu_game *g, ffxu_buf *out);

/* The owners of update's effect draws: an LE32 draw count, then one LE32
 * word per draw in the order of ffxu_effect_draws: 0 none, else
 * kind << 24 | (serial & 0xffff) << 8 | n, with kind 3 a footstep's walk
 * effect (n the character's slot) and kind 4 a death effect (n the battle
 * actor); serial is the event's. Empty when the update is no longer kept
 * (the last 32 are: about a second). */
int32_t ffxu_fx_draw_owners(ffxu_game *g, int64_t update, ffxu_buf *out);

/* The newest update whose draw owners are stored, or -1. An update's owners
 * are stored at its boundary, before its snapshot can be read: a capture
 * asked for by a snapshot's update always has them. ffxu_effect_draws hands
 * out the newest capture instead when the update asked for is no longer
 * kept, and that one is drawn after the last boundary: it has no owners yet.
 * A reader that needs them then asks for this update's capture. */
int64_t ffxu_fx_owned_update(void);

/* Lane B110: bypass the game's field-effect camera-frustum cull
 * (pppCheckViewCylinder) while an own camera draws (on != 0), or restore the
 * game's exact visibility test (on == 0, Game camera). */
void ffxu_fx_set_cull_bypass(int32_t on);

/* Lane B110: number of pppCheckViewCylinder checks bypassed since boot. */
uint64_t ffxu_fx_cull_bypassed(void);

/* Lane B393 (desert-sand): supply FFXU's drawn camera view matrix (16 floats,
 * FFX field-space g_pppCameraMatrix layout) to pppFpLoop while an own camera
 * draws (valid != 0 and view_matrix_16 non-NULL), or clear it (valid == 0). */
void ffxu_fx_set_own_camera(int32_t valid, const float *view_matrix_16);

/* Lane B393: number of pppFpLoop camera copies that used FFXU's drawn camera. */
uint64_t ffxu_fx_own_camera_applied(void);

/* Lane B110: the active map's field-program table (g_FpData) at update (or
 * newest stored update when update < 0): an LE32 count, then count 32-byte
 * records: [u16 entry_index, u16 prog_index, u16 entry_id, u16 state_flags,
 * f32 px, py, pz, sx, sy, sz]. state_flags bits: 1 active, 2 has_objects,
 * 4 placed_by_matrix, 8 hidden, 16 ended (g_FpRun + 0x1d != 0, Fp_End). */
int32_t ffxu_fx_fp_entries(ffxu_game *g, int64_t update, ffxu_buf *out);

/* Lane B354: Render World To Texture ("RWTT") orthographic camera state from
 * g_PhyreScene + 0xfc00: 96 bytes ("RWTT", LE32 generation, LE32 enabled,
 * LE32 map_code, 16 f32 matrix elements, 4 f32 ortho bounds [left, right,
 * bottom, top]). Returns 1 when populated, 0 without a game or null out. */
int32_t ffxu_fx_rwtt(ffxu_game *g, ffxu_buf *out);

#endif
