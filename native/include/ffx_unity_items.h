/*
 * FFXU (lane B151, items-page): read-only snapshot of FFX's Triangle › Items
 * page (MainMask bit 0x8, slot 3, TkMenuCtrlItem 0x008c5450). The game runs all
 * state transitions, item use, sorting, key items and target select; FFXU reads
 * the snapshot once per update and drives the game's own inputs.
 *
 * Wire format ("FXIT", version 1, little-endian):
 *   Header (64 bytes):
 *      0 char[4]  "FXIT"
 *      4 u16      version (1)
 *      6 u16      header_bytes (64)
 *      8 u32      update
 *     12 u16      flags:
 *                   0x0001 open (MainMask & 0x8)
 *                   0x0002 input_ready (focused window accepts input)
 *                   0x0004 list_scrolling (active list animating scroll)
 *                   0x0008 sort_open (g_TkMenuSubCmdWindow2 open)
 *                   0x0010 sort_is_gear (sort sub-menu / manual sort is Equipment)
 *                   0x0020 target_open (g_TkMenuItemTargetWindow open)
 *                   0x0040 target_aeons (target window lists aeons, else party)
 *                   0x0080 target_single (1 single target, 0 all targets)
 *                   0x0100 key_items_enabled (MENU_IMPORTANT_COUNTER != 0)
 *                   0x0200 sub_menu_open (world map slot 0x17 or name entry)
 *     14 u8       focus:
 *                   0 transition, 1 bar (53), 2 item_list_use (6),
 *                   3 sort_menu (25/34), 4 item_list_sort (27),
 *                   5 gear_list_sort (39), 6 key_items (47),
 *                   7 target_select (13), 8 sub_menu (7/8/17/18)
 *     15 u8       list_view: 0 items, 1 gear, 2 key_items
 *     16 u32      ctrl_state (g_TkMenuSlots[3] + 0x1c)
 *     20 u8       bar_count (0..=4)
 *     21 i8       bar_cursor (0..=3, -1 none)
 *     22 u8       sort_count (0..=2)
 *     23 i8       sort_cursor (0..=1, -1 none)
 *     24 u16      list_total (0..=200)
 *     26 u16      list_rows (row pairs for 2-col, rows for 1-col)
 *     28 i16      list_top (first visible row pair or row)
 *     30 u16      list_visible_rows (10 items/key items, 9 gear)
 *     32 i16      list_cursor (flat index row * cols + col, -1 none)
 *     34 i16      list_picked (flat grabbed index in manual sort, -1 none)
 *     36 u8       list_columns (2 items/key items, 1 gear)
 *     37 u8       pick_count (0..=2; 1 when first manual-sort pick is held)
 *     38 u8       target_count (0..=10)
 *     39 i8       target_cursor (0..=9, -1 none)
 *     40 u16      target_mask (bit i: target row i is valid)
 *     42 u16      target_item_id (g_TkMenuAbilityCommand)
 *     44 u8       target_use_kind (0 HP, 1 MP/use, 2 HP+MP, 3 rename aeon)
 *     45 u8       reserved (0)
 *     46 u16      key_item_counter (MENU_IMPORTANT_COUNTER)
 *     48 u32      main_mask (g_TkMenuMainActiveMask)
 *     52 u8[12]   reserved (0)
 *
 *   Targets (target_count * 20 bytes):
 *      0 u8 chr_id, 1 u8 member_flags, 2 u16 reserved,
 *      4 u32 hp, 8 u32 max_hp, 12 u32 mp, 16 u32 max_mp
 *
 *   Entries:
 *     When list_view == 0 (Items) or 2 (KeyItems): list_total * 4 bytes:
 *        0 u16 id (0 empty), 2 u8 count (0 empty, 1 owned key item), 3 u8 usable
 *     When list_view == 1 (Gear): list_total * 20 bytes:
 *        0 u16 slot_id, 2 u8 flags (0x01 occupied, 0x02 armor, 0x04 equipped),
 *        3 u8 owner_chr, 4 u32 gear_name_rec, 8 u8 equipped_by, 9 u8 slots,
 *       10 u8 power, 11 u8 crit, 12 u16[4] abilities
 *
 *   Strings (each u16 byte_len + raw game-encoded bytes):
 *     4 bar labels, 2 sort labels, 1 help line (g_TkMenuHelpMessage, macro-expanded).
 */

/* ffxu_items_state (lane B151): copies the newest update's Items page state
 * into a held buffer on g and returns 1 while Items is open, or 0 otherwise. */
int32_t ffxu_items_state(ffxu_game *g, ffxu_buf *out);
