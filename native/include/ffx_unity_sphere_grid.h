/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane B32, sphere-grid): the sphere grid screen's own state, which
 * the game draws on its PS2 screen and FFXU draws instead. Read-only; the
 * game reads the pad, moves the cursor, opens its panels and spends the
 * spheres itself. */
#ifndef FFX_UNITY_SPHERE_GRID_H
#define FFX_UNITY_SPHERE_GRID_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* ffxu_sphere_grid_panel (lane B32): the newest update's zoom, open list
 * panel and help line, read from the game's records (docs/formats/pc-ui.md
 * "Sphere grid helpers", "panels", "AbmapSetHelpMessage"). 4096 bytes,
 * little-endian:
 *    0 u32 magic "FXSG"        4 u16 version (1)        6 u16 bytes (4096)
 *    8 u32 update              12 u8 open (g_AbmapRunning)
 *   13 u8 zoom level (0..3: AbmapZoomScale 1, 0.5, 0.25, 0.125)
 *   14 i16 panel index (-1 none: the open panel, else the shown help
 *      page's panel)                   16 u32 handler RVA (0 for a shown
 *      help page, which is not interactive)
 *   20 u8 shown (+0x23)        21 u8 flags (+0x24)      22 u8 columns (+0x22)
 *   24 i16 rows a page (+0x16) 26 i16 cursor (+0x18)
 *   28 i16 first shown (+0x1a) 30 i16 count (+0x1e)
 *   32 u16 scroll animation (+0x26)                    34 u16 entries here
 *   36 u16 help bytes          38 u16 the current character's node
 *   40 u8[128] the help line of the node under the cursor (game encoding,
 *      AbmapSetHelpMessage), then 0 to 176
 *  176 entries, 32 bytes each, at most 64 (the count above):
 *      0 u32 the entry's +0 (a command id on the ability lists 2..5)
 *      4 u32 the entry's +8 (a menu-text id on panels 6, 7, 9, 10, 11,
 *         an item id on panel 8)
 *      8 u8 locked (+4)        9 u8 name bytes (at most 22)
 *     10 u8[22] the name in the game's encoding (panels 6, 7, 9, 10, 11
 *         only, MsMenuGetText(9, id))
 *  the rest 0.
 * Writes 4096 bytes to out (cap at least 4096); returns 4096, 0 without a
 * game. */
int32_t ffxu_sphere_grid_panel(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif