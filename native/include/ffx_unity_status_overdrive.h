/*
 * FFXU (lane B162, status-page): read-only snapshots of FFX's Triangle › Status
 * (MainMask bit 6 = 0x40, slot 6, TkMenuCtrlStatus 0x008d1e00) and Triangle ›
 * Overdrive (MainMask bit 21 = 0x200000, slot 21, TkMenuCtrlLimit 0x008d0460).
 * The game runs all state transitions and mode changes; FFXU reads only while
 * the respective page is open and drives the game's own inputs.
 *
 * ---- Status page wire format ("FXST", version 1, little-endian) ----
 *   Header (104 bytes):
 *      0 char[4]  "FXST"
 *      4 u16      version (1)
 *      6 u16      header_bytes (104)
 *      8 u32      update
 *     12 u16      flags:
 *                   0x0001 open (MainMask & 0x40)
 *                   0x0002 input_ready (state 4 or sub-page 6/8/10/12/14)
 *                   0x0004 has_weapon (weapon slot != 0xff and occupied)
 *                   0x0008 has_armor (armor slot != 0xff and occupied)
 *                   0x0010 slv_maxed (slv_available >= 99)
 *                   0x0020 is_aeon (chr_id >= 8)
 *                   0x0040 in_sub_page (sub_page >= 0)
 *     14 u8       chr_id (0..17, 0xff none)
 *     15 i8       sub_page (-1 main Status; 0..4 Auto-Abilities / Skill / Special / Black Magic / White Magic)
 *     16 u32      ctrl_state (g_TkMenuSlots[6] + 0x1c)
 *     20 u32      main_mask (g_TkMenuMainActiveMask)
 *     24 u32      hp
 *     28 u32      max_hp (effective, with equipment)
 *     32 u32      base_max_hp (without equipment)
 *     36 u32      mp
 *     40 u32      max_mp (effective, with equipment)
 *     44 u32      base_max_mp (without equipment)
 *     48 u32      total_ap (ply_save + 0x14)
 *     52 u32      ap_toward_next (ply_save + 0x18)
 *     56 u32      next_slv_total_ap (MsGetNextAP)
 *     60 u32      next_slv_remaining (0 if maxed)
 *     64 u8       slv_available (ply_save + 0x3b)
 *     65 u8       slv_spent (ply_save + 0x3c)
 *     66 u8       limit_mode (ply_save + 0x38)
 *     67 u8       limit_charge (ply_save + 0x39)
 *     68 u8       limit_charge_max (ply_save + 0x3a)
 *     69 u8       member_count (TkMenuGetPlayerListMax)
 *     70 u8       elem_strike (bits 0..4: Fire, Ice, Lightning, Water, Holy)
 *     71 u8       elem_absorb
 *     72 u8       elem_immune
 *     73 u8       elem_resist
 *     74 u8       elem_weak
 *     75 u8       sub_command_count (0..48)
 *     76 u8[8]    effective_stats (Str, Def, Mag, MDef, Agi, Luck, Eva, Acc)
 *     84 u8[8]    base_stats (without equipment)
 *     92 u16      auto_status_perm (always-on auto-statuses, a_ability +0x58)
 *     94 u16      auto_status_temp (always-on auto-statuses, a_ability +0x5a)
 *     96 u16      auto_status_extra (always-on auto-statuses, a_ability +0x5c)
 *     98 u16      active_status_perm (current statuses: bit 0 KO if hp == 0, etc.)
 *    100 u16      active_status_temp
 *    102 u16      active_status_extra
 *
 *   Fixed body after header:
 *     - i16[10]  stat_boost_pct (8 stats, HP, MP equipment % bonuses; 20 bytes)
 *     - Gear[2]  weapon, armor (2 * 20 bytes, same 20-byte layout as FXIT GearEntry)
 *     - u8[25]   status_resist (0..255 per status index 0..24; >=254 immune, >0 ward)
 *     - u16      status_resist_extra (a_ability +0x60 OR mask)
 *     - u8       status_name_count (0..48)
 *     - u16[14]  counts & SOS statuses (28 bytes):
 *                  [0] skill_learned, [1] skill_total,
 *                  [2] special_learned, [3] special_total,
 *                  [4] white_learned, [5] white_total,
 *                  [6] black_learned, [7] black_total,
 *                  [8] overdrive_learned, [9] overdrive_total,
 *                  [10] auto_ability_count,
 *                  [11] sos_status_perm, [12] sos_status_temp, [13] sos_status_extra
 *     - u16[sub_command_count]  command/auto-ability IDs for active sub-page
 *
 *   Strings (each u16 byte_len + raw game-encoded bytes):
 *     mode_name, weapon_caption, armor_caption, none_caption, sub_page_title
 *   Localized status names (status_name_count entries):
 *     u16 menu1_id, u16 byte_len, raw game-encoded bytes
 *
 * ---- Overdrive page wire format ("FXOL", version 1, little-endian) ----
 *   Header (48 bytes):
 *      0 char[4]  "FXOL"
 *      4 u16      version (1)
 *      6 u16      header_bytes (48)
 *      8 u32      update
 *     12 u16      flags:
 *                   0x0001 open (MainMask & (1 << 21))
 *                   0x0002 input_ready (focused window accepts input)
 *                   0x0004 list_scrolling (active list animating scroll)
 *                   0x0008 is_aeon (chr_id >= 8)
 *                   0x0010 is_yuna_aeons (chr_id == 1, tab 0 lists Aeons)
 *     14 u8       focus: 0 transition, 1 bar (3), 2 overdrives_list (9), 3 modes_list (6)
 *     15 u8       chr_id (0..17, 0xff none)
 *     16 u32      ctrl_state (g_TkMenuSlots[21] + 0x1c)
 *     20 u32      main_mask (g_TkMenuMainActiveMask)
 *     24 i8       bar_cursor (0 Overdrives, 1 Overdrive Modes, -1 none)
 *     25 u8       selected_mode (ply_save + 0x38)
 *     26 u8       limit_charge (ply_save + 0x39)
 *     27 u8       limit_charge_max (ply_save + 0x3a)
 *     28 u32      obtained_modes (ply_save + 0x88)
 *     32 i16      list_cursor (active window +0x48, -1 none)
 *     34 i16      list_top (active window +0x32)
 *     36 u16      list_visible_rows (active window +0x3a, default 7)
 *     38 u16      list_total (active window +0x30)
 *     40 u8       mode_count (0..20, in MN2_OVERDRIVE_ORDER)
 *     41 u8       learned_mode_count
 *     42 u8       tech_count (0..32)
 *     43 u8       member_count (TkMenuGetPlayerListMax)
 *     44 u32      reserved (0)
 *
 *   Mode entries (mode_count * 8 bytes):
 *      0 u8 mode_id (0..16), 1 u8 mode_flags (0x01 learned, 0x02 selected, 0x04 learnable),
 *      2 i8 game_list_index (0..N-1 in LIMIT_WINDOW2 if learned, else -1), 3 u8 reserved,
 *      4 u16 remaining (ply_save + 0x60 + 2*id), 6 u16 required (initial ply_save.bin count)
 *
 *   Technique entries (tech_count * 4 bytes):
 *      0 u16 id (command id or aeon chr_id 8..15, 0 gap), 2 u8 kind (1 cmd, 2 aeon, 0 gap), 3 u8 learned
 *
 *   Strings (each u16 byte_len + raw game-encoded bytes):
 *     2 bar labels (Overdrives, Overdrive Modes), category_name, help line (g_TkMenuHelpMessage),
 *     then mode_count pairs of (mode_name, mode_help).
 */

/* ffxu_status_state (lane B162): copies the newest update's Status page state
 * into a held buffer on g and returns 1 while Status is open, or 0 otherwise. */
int32_t ffxu_status_state(ffxu_game *g, ffxu_buf *out);

/* ffxu_overdrive_menu_state (lane B162): copies the newest update's Overdrive
 * page state into a held buffer on g and returns 1 while Overdrive is open, or 0 otherwise. */
int32_t ffxu_overdrive_menu_state(ffxu_game *g, ffxu_buf *out);

/* One playable character's S.Lv AP progress (lane B277, party-bars):
 * ap_toward_next (ply_save + 0x18), next_slv_total_ap (MsGetNextAP),
 * slv_available (ply_save + 0x3b), slv_spent (ply_save + 0x3c). */
typedef struct ffxu_party_ap_entry {
    uint32_t ap_toward_next;
    uint32_t next_slv_total_ap;
    uint8_t slv_available;
    uint8_t slv_spent;
    uint8_t _pad[2];
} ffxu_party_ap_entry;

/* ffxu_party_ap_progress (lane B277): fills 8 entries (characters 0..7) into out
 * (cap >= 8) and returns 8 while PLY_ROM is mapped, or 0 otherwise. Allocation-free. */
uint32_t ffxu_party_ap_progress(ffxu_game *g, ffxu_party_ap_entry *out, uint32_t cap);
