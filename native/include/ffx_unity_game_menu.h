/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lane menu-instant-select): the game's own menu that is up, and putting its cursor on a row in one step
 * (native/ffx-unity-core/src/menu_select.rs). Included by ffx_unity.h. */
#ifndef FFX_UNITY_GAME_MENU_H
#define FFX_UNITY_GAME_MENU_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;

/* The menus known. More may come; a caller skips a kind it does not know. */
#define FFXU_GAME_MENU_NONE 0            /* none up; in a request: whichever is up */
#define FFXU_GAME_MENU_AIRSHIP_LIST 1    /* the airship's list of destinations (hi/hiku2100, map 382) */
#define FFXU_GAME_MENU_AIRSHIP_MENU 2    /* the airship's List / Input / Search */
#define FFXU_GAME_MENU_AIRSHIP_CONFIRM 3 /* the airship's "travel here?" question: read only */

typedef struct ffxu_game_menu {
    uint32_t kind;       /* FFXU_GAME_MENU_*; 0: no supported menu is up, and the rest is 0 */
    int32_t row;         /* the cursor's row, 0-based */
    int32_t count;       /* its rows */
    int32_t top;         /* the first row shown */
    int32_t visible;     /* how many rows are shown at once */
    int32_t picked;      /* the question: the list's row it asks about; -1 in any other menu */
    uint32_t selectable; /* 1 when ffxu_game_menu_select takes it, 0 for a menu that is only read */
} ffxu_game_menu;

/* Reads the menu that is up into out. Returns 1 with one, 0 without (out is all 0 then). Nothing is written to the
 * game. */
int32_t ffxu_game_menu_state(ffxu_game *g, ffxu_game_menu *out);

/* Asks for the cursor of the menu that is up on row (0-based), and with trigger != 0 for a Confirm there, in the next
 * of the game's updates: in one step, without the direction keys and without the game's cursor sound. kind: the menu
 * it is for, or 0 for whichever is up. Returns a ticket (> 0), or 0 with ffxu_last_error when it is refused at once:
 * no such menu, no such row, the game paused, a shared battle, or another request still on its way. */
int64_t ffxu_game_menu_select(ffxu_game *g, uint32_t kind, int32_t row, int32_t trigger);

/* How a ticket's request went: 0 on its way, 1 done (the game drew the row, or took the Confirm on it), -1 refused
 * (the reason in buf, NUL-terminated, when it fits cap), -2 not the last request's ticket. A request the game does not
 * get to within a few updates is refused, never kept for a later menu. */
int32_t ffxu_game_menu_select_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
