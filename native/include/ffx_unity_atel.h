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
 * "summary:" before any form (lane C2) gives each worker an instructionCount
 * in place of its instructions (no text, no native names): the shadow's
 * roomScript check, which compares counts only.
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

/* ---- Lane B73 (atel-breaks): watches & instruction breakpoints ---------- */

/* Storage-0 offset of story progress (g_SaveData + 0x0bec = STORAGE0 + 0x0a00, u16). */
#define FFXU_ATEL_STORY_PROGRESS_OFFSET 0x0a00u

/* Arm a memory-write watch on storage-0 offset (0x0000..0x0fff; 0x0a00 is
 * story progress, width 2). width is 1, 2, or 4 bytes. target_value < 0
 * breaks on any change; >= 0 breaks when the value becomes target_value.
 * Returns 1 on success, 0 on error (see ffxu_last_error). */
int32_t ffxu_atel_watch_set(ffxu_game *g, uint32_t storage0_offset, uint8_t width, int32_t target_value);

/* Disarm the active watch. Returns 1 on success. */
int32_t ffxu_atel_watch_clear(ffxu_game *g);

/* Set an opcode-0x40 instruction breakpoint (at most 4 per controller) at
 * code_offset relative to controller's active script code start. Applied
 * synchronously while paused, or on the game thread at the next boundary
 * while running. Returns 1 on success, 0 on error (see ffxu_last_error). */
int32_t ffxu_atel_bp_set(ffxu_game *g, uint32_t controller, uint32_t code_offset);

/* Clear one instruction breakpoint and restore its original opcode byte.
 * Returns 1 if found and cleared, 0 otherwise. */
int32_t ffxu_atel_bp_clear(ffxu_game *g, uint32_t controller, uint32_t code_offset);

/* Clear all instruction breakpoints across all controllers and restore every
 * written byte. Returns the number cleared (or negative on error). */
int32_t ffxu_atel_bp_clear_all(ffxu_game *g);

/* Packed (hit_seq << 32) | generation token (two relaxed atomic loads; zero
 * allocation). Poll this per frame when open or watch-armed and call
 * ffxu_atel_breaks_state only when the token changes. */
uint64_t ffxu_atel_breaks_seq(ffxu_game *g);

/* Current watch config, active breakpoints, and pending hit as UTF-8 JSON:
 * {generation, storyProgress,
 *  watch:{armed,storage0Offset,addr,width,hasTarget,target,current},
 *  breakpoints:[{controller,slot,codeOffset,pc,origByte,applied}],
 *  hit:{seq,kind,source,update,controller,worker,entry,level,pc,pcOffset,
 *       oldValue,newValue,storage0Offset,width,nativeId,nativeName} | null}.
 * Standard FFXU text buffer convention. */
int32_t ffxu_atel_breaks_state(ffxu_game *g, char *buf, uint32_t cap);

/* Acknowledge/dismiss the pending hit matching hit_seq. Returns 1 if cleared. */
int32_t ffxu_atel_break_ack(ffxu_game *g, uint64_t hit_seq);

/* FNV-1a 64-bit checksum and byte length of controller's active script block
 * in live game memory (for byte-exact restore checks). Returns 1 on success. */
int32_t ffxu_atel_block_checksum(ffxu_game *g, uint32_t controller, uint64_t *out_hash, uint32_t *out_len);

/* Lane C2 (atel-vm): the record of the game's Atel interpreter the C# VM
 * replays. ffxu_enable_atel_shadow before ffxu_start turns it on (the
 * shadow's --shadow); nothing is hooked otherwise. Script_Run and
 * AtelDecodeSignal then run ffx-rust's interpreter over a recording host.
 * ffxu_atel_shadow_log hands out the record of the update that ended at the
 * boundary whose snapshot counts `update` (the last eight are kept), held
 * until the next call. A run of records, each a tag byte then little-endian
 * fields:
 *   'R' w, mode, callbacks (u32)      a Script_Run starts
 *   'D' index, level (u32, i32)       an AtelDecodeSignal starts
 *   'S' line, 64 bytes                a line as it was before the epoch's first touch
 *   'W' line, 64 bytes                a line the epoch wrote, at the epoch's end
 *   'A' line, 64 bytes                after an external call: a line the
 *                                     interpreter wrote earlier in the run that
 *                                     the call changed, as the call left it
 *   'I' insn (u32: opcode << 24 | operand)  an instruction runs
 *   'C' addr (u32), n (u8), n words, eax (u32)  a game function was called
 *   'N' id, worker, args, stack, EAX (u32)  a native's start handler ran
 *   'P' id, worker, args (u32), result (u8)  its poll handler ran
 *   'F' id, worker, args, stack (u32), kind (u8: 0 none, 1 int,
 *       2 float), value (u32)  its finish handler ran; the push of the
 *       value (Script_FinishNative's) is the interpreter's write, as is
 *       Script_CallNative's camera FLAGS2 flag
 *   'E' result (u32)                  the call returned
 *   'X'                               the update's record was cut at 32 MiB
 * An epoch ends at each external call (C, N, P, F) and at E; its W lines come
 * before the call, its A lines right after it. Returns 1 when kept, 0 otherwise (out cleared). */
void ffxu_enable_atel_shadow(void);
int32_t ffxu_atel_shadow_log(uint32_t update, ffxu_buf *out);

#endif
