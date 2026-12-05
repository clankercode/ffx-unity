#ifndef FFX_UNITY_ATEL_H
#define FFX_UNITY_ATEL_H

/* Included by ffx_unity.h. Lane B68 (atel-view): read-only Atel script
 * disassembly and live VM worker sampling. */

/* Annotated disassembly of the current running script (when which is NULL or
 * empty) or a named script (event name such as "bsil0200", map number "70" /
 * "map:70", monster "m001", live controller "ctrl:N", or full archive path),
 * as UTF-8 JSON:
 * {ready, battle, map, event, level, source, controller, cameraWorker,
 *  actorCount, controllers:[{controller,workers,actors}],
 *  workers:[{index,kind,kindName,isActor,isCamera,
 *            entries:[{index,offset}], labels:[{index,offset}],
 *            instructions:[{offset,text,native?,nativeId?}]}],
 *  reason?}.
 * Built once per script and cached; a room change drops the cache.
 * Standard FFXU text buffer convention: returns UTF-8 byte length excluding NUL
 * (also when buf is NULL or cap is insufficient), or negative on error. */
int32_t ffxu_atel_disasm(ffxu_game *g, const char *which, char *buf, uint32_t cap);

/* Live state of every worker across active Atel controllers, from the shared
 * frame-boundary sampler, into a held binary buffer ("ATLW"):
 *   0..4:  magic "ATLW"
 *   4..12: LE64 seq (monotonic; one more for each boundary sampled)
 *   12..16: LE32 count
 *   Then per worker (24 bytes):
 *     0:     u8 controller (0..6)
 *     1:     u8 level (0..8)
 *     2:     u8 wait (level::STATE; 0 = none, 1 = reply wait, 2 = entry wait)
 *     3:     u8 flags (bit 0 = has_instruction, bit 1 = pc_moved (since
 *                      the boundary before; never across a gap),
 *                      bit 2 = is_actor, bit 3 = has_pc_offset,
 *                      bit 4 = native_wait (level +0x1e: polling a
 *                      multi-frame native, opcodes 0x35/0x58))
 *     4..6:  LE16 index
 *     6..8:  LE16 entry
 *     8..12: LE32 pc (raw guest address, 0 if none)
 *     12..16: LE32 pc_offset (code offset, 0xffffffff if unavailable)
 *     16:    u8 opcode (0..127 when flags & 1)
 *     17:    u8 reserved (0)
 *     18..20: LE16 operand (when flags & 1)
 *     20..24: LE32 address (worker struct guest address)
 * All workers are returned (count is the number of records; the buffer is
 * held by the game handle until the next call).
 * Returns 1 when a non-empty buffer is written, 0 otherwise (out cleared).
 * Polling it keeps the sampler running for 1 s; while nobody polls, the
 * sampler costs two relaxed loads a boundary. Call from the main thread. */
int32_t ffxu_atel_workers(ffxu_game *g, ffxu_buf *out);

#endif
