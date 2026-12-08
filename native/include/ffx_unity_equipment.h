/* Lane B153 (equipment-page): read-only snapshot of FFX's Triangle-menu
 * Equipment page (MainMask bit 4 / 0x10, slot 4, TkMenuCtrlEquip).
 *
 * Included by ffx_unity.h inside extern "C".
 *
 * Wire format ("FXEQ", version 1, little-endian):
 *   Header (72 bytes):
 *     [0..4]   magic "FXEQ"
 *     [4..6]   version (1)
 *     [6..8]   flags (bit 0 open, 1 list_open, 2 input_ready, 3 list_scrolling,
 *                     4 dialog_open, 5 dialog_yesno, 6 can_switch_member)
 *     [8..12]  update (uint32)
 *     [12..16] ctrl_state (uint32, TkMenuCtrlEquip +0x1c, 0..=30)
 *     [16]     current_player (uint8, 0..7 or 0xff)
 *     [17]     player_pos (uint8, index in players[0..player_count])
 *     [18]     player_count (uint8, 0..=8)
 *     [19]     alt_mode (uint8: 0 weapon, 1 armour)
 *     [20..22] list_cursor (int16)
 *     [22..24] list_first (int16)
 *     [24..26] list_visible (uint16)
 *     [26..28] list_count (uint16)
 *     [28..30] dialog_cursor (uint16)
 *     [30..32] equip_used (uint16)
 *     [32..34] equip_max (uint16, 200)
 *     [34..36] weapon_count (uint16, current member's weapons)
 *     [36..38] armour_count (uint16, current member's armours)
 *     [38..40] entry_count (uint16)
 *     [40..48] players[8] (uint8 character ids in L1/R1 menu order, 0xff unused)
 *     [48..52] hp (int32)
 *     [52..56] max_hp (int32)
 *     [56..60] mp (int32)
 *     [60..64] max_mp (int32)
 *     [64..72] stats[8] (uint8: Str, Def, Mag, MDef, Agi, Luck, Eva, Acc)
 *   Worn records (2 * 40 = 80 bytes: worn weapon then worn armour)
 *   Text blobs (each uint16 len + raw FFX text bytes):
 *     help, dialog_text, dialog_yes, dialog_no
 *   Entries (entry_count * 40 bytes, same EquipmentGear layout):
 *     [0..2]   slot_id (uint16, 0x5000+slot or 0xffff for unequip/none)
 *     [2]      entry_flags (bit 0 valid, 1 is_armor, 2 equipped_by_current,
 *                           3 equipped_by_other, 4 unequip, 5 celestial:
 *                           weapon with equip_flags bit 0x01 or formula 0x11..0x13)
 *     [3]      equip_flags (uint8, raw g_Equipment +0x03)
 *     [4..8]   gear_name_rec (uint32, UiText.GearName key, 0 none)
 *     [8]      owner_chr (uint8, 0xff none)
 *     [9]      equipped_by (uint8, 0xff nobody)
 *     [10]     formula (uint8)
 *     [11]     power (uint8)
 *     [12]     crit (uint8)
 *     [13]     slots (uint8, effective 0..4)
 *     [14..22] abilities[4] (uint16)
 *     [22..24] reserved (uint16, 0)
 *     [24..28] preview_max_hp (int32)
 *     [28..32] preview_max_mp (int32)
 *     [32..40] preview_stats[8] (uint8)
 */

/* Copies the newest update's Equipment page state record ("FXEQ" v1) into a
 * held buffer on g and returns 1 while Equipment is open, or 0 without a game
 * or while Equipment is closed (*out is cleared). */
int32_t ffxu_equipment_state(ffxu_game *g, ffxu_buf *out);
