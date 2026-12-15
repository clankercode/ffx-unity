/* FFXU (lane B421, mix-tracker): Rikku's Mix table, live Mix event stream, and item inventory snapshot. */
#ifndef FFX_UNITY_MIX_H
#define FFX_UNITY_MIX_H

#include <stdint.h>
#include "ffx_unity_core.h"

#ifdef __cplusplus
extern "C" {
#endif

/* Writes the Mix pair -> result table ("FXMX" v1) loaded from battle/kernel/prepare.bin
 * (and refreshed from live g_MixTable 0x01730870 when a Mix executes).
 * Layout:
 *   +0  char[4] "FXMX"
 *   +4  u16     version (1)
 *   +6  u16     item_count (N)
 *   +8  u16[N*(N+1)/2] lower-triangle result command IDs:
 *               index(lo, hi) = hi*(hi+1)/2 + lo  (for 0 <= lo <= hi < N)
 * Returns 1 when a table is available, 0 otherwise. */
int32_t ffxu_mix_table(ffxu_game *g, ffxu_buf *out);

/* Monotonically increasing sequence number of the latest recorded Mix event (0 before any Mix). */
uint32_t ffxu_mix_event_seq(ffxu_game *g);

/* Copies all recorded Mix events with seq > since_seq into `out` (16 bytes each):
 *   +0  u32 seq
 *   +4  u32 update
 *   +8  u16 item_a  (full item id, 0x2000..0x206f)
 *   +10 u16 item_b  (full item id, 0x2000..0x206f)
 *   +12 u16 result  (mixed command id)
 *   +14 u8  actor   (battler index, 6 = Rikku)
 *   +15 u8  reserved
 * Returns the number of events written (0 when none). */
int32_t ffxu_mix_events(ffxu_game *g, uint32_t since_seq, ffxu_buf *out);

/* Reads the party's 112-slot item inventory (g_SaveItemIds 0x0113095c, g_SaveItemCounts 0x01130b5c).
 * Computes a 64-bit FNV-1a hash; if it equals `last_hash`, returns 0 without writing `out`.
 * Otherwise writes `*out_hash = hash`, writes 4 bytes per non-empty item slot:
 *   +0  u16 item_id (0x2000..0x206f)
 *   +2  u8  count   (1..99)
 *   +3  u8  slot    (0..111)
 * and returns 1. Returns -1 when memory is unavailable. */
int32_t ffxu_mix_inventory(ffxu_game *g, uint64_t last_hash, uint64_t *out_hash, ffxu_buf *out);

#ifdef __cplusplus
}
#endif

#endif
