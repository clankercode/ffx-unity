#ifndef FFX_UNITY_DIAGNOSTICS_H
#define FFX_UNITY_DIAGNOSTICS_H

/* Development only. Call before ffxu_start to report Atel waits once per stall. */
void ffxu_enable_atel_stall_check(void);

/* Lane B333 (double-input-speed): drains per-update pad trace samples (active
 * only when FFXU_INPUT_TRACE=1 was set before ffxu_start). Returns the text's
 * length; a short buffer is left unwritten. */
int32_t ffxu_input_trace_drain(char *buf, uint32_t cap);

/* What the host has used of the game's memory, as JSON:
 * heap_size, heap_used (where the heap's last block ends), heap_from ("walk":
 * a walk of the blocks of a heap that gives a freed block only to a request
 * of the same size, so the high-water mark, with heap_blocks and
 * heap_largest; "host": the heap's own figure, those two then 0),
 * regions, mapped, largest_gap (of the 4 GB address space), overlays,
 * virtual_allocs, cloth_setups and cloth_empty (the cloth set-ups the game
 * has built, and those with a piece without vertices), plus
 * render_texture_quality (Phyre_PRenderInterface +0x1340), settings_quality
 * (*g_Settings +0x0c), and settings_texture_quality (*g_Settings +0x34;
 * each -1 before init). Empty before the game
 * runs; still answered after the game thread has ended. For a reading every
 * few seconds, not every frame. Returns the text's length; a short buffer is
 * left unwritten. */
int32_t ffxu_host_memory(ffxu_game *g, char *buf, uint32_t cap);

/* Review of B195 (cutscene-smooth): the native fast paths' verify counts as text,
 * "verify 0|1" then one line per fast path (skeleton_bounds, calc_element):
 * checked N mismatches M bytes B fallbacks F, the branch counts, then the fast
 * and fallback call counts. Verify (each fast call compared byte for byte with
 * the game's own function) runs only with FFXU_FAST_VERIFY=1 set before
 * ffxu_start (the player's --fast-paths-verify). With FFXU_FAST_VERIFY=plant
 * (tests) a last line "calc_element_planted ..." counts the rare branches
 * planted onto live characters. Returns the text's length, -1 on an error. */
int32_t ffxu_fast_paths_verify(char *buf, uint32_t cap);

/* Lane N3 (host-cost). Only with FFXU_HOST_COST=1 in the environment before
 * ffxu_start (else an empty line): where the game's main thread spent its
 * frames since the last call, then a new window. One line of "key value"
 * pairs: per part of a frame (frame, animate, update, render, flip) its calls,
 * mean ms and longest ms (frames, frame_ms, frame_max, ...); wall_ms; the
 * time per frame outside PApplication::frame (outside_ms: the limiter's sleep
 * and the loop's own work); the main thread's CPU ms per frame (cpu_ms); and
 * Sg_CanSpeedUp's answers (speed_up_yes, speed_up_no); world_draws_skipped:
 * the game's 3D world draws skipped so far (lane N3; FFXU never shows them,
 * FFXU_GAME_WORLD_RENDER=1 keeps them); vfx_draws_skipped: the effects'
 * mesh draws skipped (FFXU_SKIP_VFX_DRAW=1 only). With the host's
 * sampler on (FFX_HOST_SAMPLE) and a non-empty name (letters, digits, - and
 * _ kept), the window's samples are written to
 * <FFX_HOST_SAMPLE>.<name>.{entries,pc,cpu}.tsv and " samples written" ends
 * the line; with an empty name the sampler's window only starts over.
 * Returns the text's length; a short buffer is left unwritten. */
int32_t ffxu_host_cost(ffxu_game *g, const char *name, char *buf, uint32_t cap);

/* Lane B433 (frame-telemetry): one completed PApplication::frame on the game's
 * main thread (80 bytes, exact layout). */
typedef struct ffxu_telemetry_row {
    uint64_t seq;
    uint64_t wall_ns;
    uint64_t frame_ns;
    uint64_t animate_ns;
    uint64_t update_ns;
    uint64_t render_ns;
    uint64_t flip_ns;
    uint64_t sleep_ns;
    uint32_t ticks;
    uint32_t speed_milli;
    uint16_t speed_up_yes;
    uint16_t speed_up_no;
    uint32_t flags;
} ffxu_telemetry_row;

/* Enables (enabled != 0) or disables (enabled == 0) per-game-update telemetry
 * recording. Off by default (hooks are chained at boot and check one relaxed
 * atomic flag; off = no recording). */
void ffxu_telemetry_set_enabled(ffxu_game *g, int32_t enabled);

/* Returns 1 when per-game-update telemetry recording is enabled, else 0. */
int32_t ffxu_telemetry_is_enabled(ffxu_game *g);

/* Copies up to max_rows newest rows with seq > after_seq (chronological order)
 * into out_rows with zero allocations. Returns count written. */
int32_t ffxu_telemetry_read(ffxu_game *g, ffxu_telemetry_row *out_rows, uint32_t max_rows, uint64_t after_seq);

#endif
