#ifndef FFX_UNITY_MESH_MATRICES_H
#define FFX_UNITY_MESH_MATRICES_H

/* Included by ffx_unity.h. Lane B419 (mimic-look): active off-world character
 * slots (ClassCharacter +0x20 != 0, placed in PhyreScene cluster +0x1234
 * instead of the normal world cluster +0x11e4, e.g. Omega Ruins Mimics m251,
 * m252, m253, m256) and per-frame extra mesh instances queued through
 * graphicAddMeshMatrix (0x00639170, drawn by PhyreScene_DrawMeshMatrices).
 * Reads only.
 *
 * The data recorded for update's boundary (the snapshot the caller draws;
 * negative: the newest): "MMTX", LE32 update, LE32 off_world_count, LE32
 * entry_count, then off_world_count LE16 slots (padded with 2 zero bytes when
 * odd), then entry_count 68-byte records: LE16 slot, LE16 signed model_id (-1
 * for all models of the actor), and 16 LE32 IEEE-754 float row-major 4x4
 * matrix entries. The last four updates are kept; one no longer or not yet
 * kept is answered with the nearest. Returns 1, or 0 with an empty buffer when
 * none is recorded or out is NULL. The result has its own storage: it stays
 * valid until the next call of this function. */
int32_t ffxu_mesh_matrices(ffxu_game *g, int64_t update, ffxu_buf *out);

#endif
