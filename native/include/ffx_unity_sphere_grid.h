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

/* ffxu_sphere_grid_board: the newest update's extended sphere grid board
 * snapshot ("FXSB" v1), read-only from g_Abmap, g_AbmapPad, g_PlySave, save
 * inventory, panel.bin, item.bin and sphere.bin. 24576 bytes, little-endian:
 *   Header (80 bytes, offsets 0..80):
 *      0 u8[4] magic "FXSB"     4 u16 version (1)        6 u32 bytes (24576)
 *     10 u32 update            14 u8 open (g_Abmap != 0 && g_AbmapRunning != 0)
 *     15 u8 grid_kind (0..2)   16 u8 tex_set (+0x116a4: 0=dat00, 2=dat12)
 *     17 u8 current_chr        18 u8 joined_mask        19 u8 zoom
 *     20 u8 tilt               21 u8 fade_frame         22 u8 busy_flags
 *        bit 0: saved_state_rva != 0 (+0x115b0)
 *        bit 1: free stick moving (+0x115cd != 0)
 *        bit 2: item frame tween (pad +0x1a34 != 0)
 *        bit 3: warp/activation VFX active ([0x01a8607e] != 0)
 *        bit 4: target pulse active (+0x115c3 == 1)
 *        bit 5: move-confirm header shown (pad +0x1d63 != 0)
 *        bit 6: quit-confirm header shown (pad +0x20a3 != 0)
 *     23 u8 cmd_panel_locked (panel 7: bit 0 Move locked, bit 1 Use locked)
 *     24 u32 state_rva         28 u32 saved_state_rva
 *     32 u16 cursor_node       34 u16 move_start        36 u16 move_target
 *     38 u16 selected_sphere_item (panel 8 cursor entry +8, or 0)
 *     40 i32 pending_slv       44 f32 cam_x             48 f32 cam_y
 *     52 u16 cluster_count (<=128)  54 u16 node_count (<=1024)
 *     56 u16 link_count (<=1024)    58 u16 kind_count (<=130)
 *     60 u16 sphere_count (<=32)    62..80 zero padding (18 bytes)
 *   Characters (7 * 16 = 112 bytes, offsets 80..192; 16 bytes each):
 *     +0 u16 node              +2 u8 slv_avail          +3 u8 slv_spent
 *     +4 f32 world_x           +8 f32 world_y          +12 f32 radius
 *   Clusters (128 * 8 = 1024 bytes, offsets 192..1216; 8 bytes each):
 *     +0 i16 x                 +2 i16 y                 +4 u16 maho_kind
 *     +6 u16 pad (0)
 *   Nodes (1024 * 12 = 12288 bytes, offsets 1216..13504; 12 bytes each):
 *     +0 i16 x                 +2 i16 y                 +4 u16 kind
 *     +6 u16 cluster           +8 u8 act_mask           +9 u8 flags
 *    +10 u16 move_cost
 *   Links (1024 * 8 = 8192 bytes, offsets 13504..21696; 8 bytes each):
 *     +0 u16 a                 +2 u16 b                 +4 u16 anchor
 *     +6 u8 travelled          +7 u8 flags
 *   Node Kinds (130 * 8 = 1040 bytes, offsets 21696..22736; 8 bytes each):
 *     +0 u16 bits              +2 u16 command           +4 u8 amount
 *     +5 u8 glyph              +6 u16 pad (0)
 *   Spheres (32 * 12 = 384 bytes, offsets 22736..23120; 12 bytes each):
 *     +0 u16 item_id           +2 u8 sphere_id          +3 u8 count
 *     +4 u16 behaviour         +6 u16 activates         +8 u8 range
 *     +9 u8 special           +10 u16 pad (0)
 *   23120..24576 zero padding.
 * Writes 24576 bytes to out (cap at least 24576); returns 24576, 0 without a
 * game or enough room. */
int32_t ffxu_sphere_grid_board(ffxu_game *g, uint8_t *out, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif