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
 *   kind (1 footstep, 2 death), update, slot, id, a, b, c, d, x, y, z, 0.
 * update: the game update the event happened in; the snapshot showing its
 * result has update + 1. slot and id: the character's, as a snapshot's
 * Actor (slot -1 when it is none). x, y, z: float32 bits, field space.
 * Footstep: the lower foot's position; a the step sound's kind
 * (SndKickFoot's: 0 run, 1 walk, 2 and 3 swimming, 4 cloth, 5; 0xff no
 * sound), b the sound id it plays (0 none), c the character's map id word
 * (the ground under it: bits 0-6 map id, 9-10 effect, 13-14 water, 15-16
 * sound), d = Ch_IdGetEffectTable | kick << 8 | variation << 16 |
 * party << 24.
 * Death: the character's position; a the battle actor (0x14..0x1b the
 * monsters), b the death kind (2-5 the four fades, 7 shattering, 8 a fade
 * without sound), c the effect's id, d 0.
 * At most 256 events are kept between calls (the oldest are dropped). */
int32_t ffxu_fx_events(ffxu_game *g, ffxu_buf *out);

/* The owners of update's effect draws: an LE32 draw count, then one LE32
 * word per draw in the order of ffxu_effect_draws: 0 none, else
 * kind << 24 | n with kind 3 a walk effect (n the character's slot) and
 * kind 4 a death effect (n the battle actor). Empty when the update is no
 * longer kept (the last six are). */
int32_t ffxu_fx_draw_owners(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
