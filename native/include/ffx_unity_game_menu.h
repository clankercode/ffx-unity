/* SPDX-License-Identifier: MIT OR Apache-2.0
 * FFXU (lanes menu-instant-select, menu-instant-select-lists): the game's own menu that is up, and putting its cursor
 * on a row in one step (native/ffx-unity-core/src/menu_select.rs and menu_select/engine.rs). Included by ffx_unity.h. */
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
#define FFXU_GAME_MENU_MAIN 4            /* the Triangle menu's own list */
#define FFXU_GAME_MENU_TABS 5            /* the tab bar of Items, Overdrive, Aeons or a shop */
#define FFXU_GAME_MENU_ITEMS 6           /* Items > Use */
#define FFXU_GAME_MENU_ITEM_SORT 7       /* Items > Sort > Manual */
#define FFXU_GAME_MENU_GEAR_SORT 8       /* Items > Sort Equipment > Manual */
#define FFXU_GAME_MENU_KEY_ITEMS 9       /* Items > Key Items: no Confirm */
#define FFXU_GAME_MENU_ABILITIES 10
#define FFXU_GAME_MENU_EQUIPMENT 11      /* the weapons or armour of a member */
#define FFXU_GAME_MENU_OVERDRIVES 12     /* no Confirm */
#define FFXU_GAME_MENU_OVERDRIVE_MODES 13
#define FFXU_GAME_MENU_AEON_GROWTH 14    /* an aeon's abilities to teach */
#define FFXU_GAME_MENU_AEON_STATS 15     /* an aeon's stats to raise */
#define FFXU_GAME_MENU_CUSTOMIZE_GEAR 16
#define FFXU_GAME_MENU_CUSTOMIZE_ABILITIES 17
#define FFXU_GAME_MENU_GEAR_SHOP_BUY 18
#define FFXU_GAME_MENU_GEAR_SHOP_SELL 19
#define FFXU_GAME_MENU_ITEM_SHOP_BUY 20
#define FFXU_GAME_MENU_ITEM_SHOP_SELL 21
#define FFXU_GAME_MENU_DIALOG_CHOICE 22  /* a choice in a dialog window: its answer is the player's, so no Confirm */

/* What ffxu_game_menu_select takes now (ffxu_game_menu.can). */
#define FFXU_GAME_MENU_CAN_SELECT 1
#define FFXU_GAME_MENU_CAN_TRIGGER 2

typedef struct ffxu_game_menu {
    uint32_t kind;       /* FFXU_GAME_MENU_*; 0: no supported menu is up, and the rest is 0 */
    int32_t row;         /* the cursor's row, 0-based */
    int32_t count;       /* its rows */
    int32_t top;         /* the first row shown; a list of two columns counts its entries, left then right */
    int32_t visible;     /* how many rows are shown at once */
    int32_t picked;      /* the airship's question: the list's row it asks about; the sorts: the row taken up; else -1 */
    uint32_t can;        /* FFXU_GAME_MENU_CAN_*; 0 for a menu that is only read, or that moves just now */
} ffxu_game_menu;

/* Reads the menu that is up into out. Returns 1 with one, 0 without (out is all 0 then). Nothing is written to the
 * game. */
int32_t ffxu_game_menu_state(ffxu_game *g, ffxu_game_menu *out);

/* Asks for the cursor of the menu that is up on row (0-based), and with trigger != 0 for a Confirm there, in the next
 * of the game's updates: in one step, without the direction keys and without the game's cursor sound. kind: the menu
 * it is for, or 0 for whichever is up. Returns a ticket (> 0), or 0 with ffxu_last_error when it is refused at once:
 * no such menu, no such row, a menu that does not take it (can), the game paused, a shared battle, or another request
 * still on its way. The Triangle menu's lists, the shops and a dialog's choice take it in an update in which the player
 * presses nothing; a trigger the game itself refuses leaves the menu as it was. */
int64_t ffxu_game_menu_select(ffxu_game *g, uint32_t kind, int32_t row, int32_t trigger);

/* How a ticket's request went: 0 on its way, 1 done (the game drew the row, or took the Confirm on it), -1 refused
 * (the reason in buf, NUL-terminated, when it fits cap), -2 not the last request's ticket. A request the game does not
 * get to within a few updates is refused, never kept for a later menu. */
int32_t ffxu_game_menu_select_result(ffxu_game *g, int64_t ticket, char *buf, uint32_t cap);

#ifdef __cplusplus
}
#endif

#endif
