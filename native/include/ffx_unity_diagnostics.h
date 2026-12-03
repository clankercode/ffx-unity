#ifndef FFX_UNITY_DIAGNOSTICS_H
#define FFX_UNITY_DIAGNOSTICS_H

/* Development only. Call before ffxu_start to report Atel waits once per stall. */
void ffxu_enable_atel_stall_check(void);

/* What the host has used of the game's memory, as JSON:
 * heap_size, heap_used (where the heap's last block ends), heap_from ("walk":
 * a walk of the blocks of a heap that gives a freed block only to a request
 * of the same size, so the high-water mark, with heap_blocks and
 * heap_largest; "host": the heap's own figure, those two then 0),
 * regions, mapped, largest_gap (of the 4 GB address space), overlays,
 * virtual_allocs, cloth_setups and cloth_empty (the cloth set-ups the game
 * has built, and those with a piece without vertices). Empty before the game
 * runs; still answered after the game thread has ended. For a reading every
 * few seconds, not every frame. Returns the text's length; a short buffer is
 * left unwritten. */
int32_t ffxu_host_memory(ffxu_game *g, char *buf, uint32_t cap);

#endif
