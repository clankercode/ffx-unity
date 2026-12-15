#ifndef FFX_UNITY_BATTLE_H
#define FFX_UNITY_BATTLE_H

/* Included by ffx_unity.h. The battle UI's data that the game-state API's
 * snapshot does not carry, read at each update's boundary on the game thread.
 *
 * ffxu_battle_view: held bytes (copy before the next call), little-endian:
 *   header (76 bytes)
 *      0 u32 magic "FXBV"        4 u16 version (6)       6 u16 header bytes
 *      8 u32 update             12 u8 in battle         13 u8 preview set
 *     14 u8 preview actor       15 u8 preview CTB rank  16 u32 preview targets
 *     20 u16 preview command    22 u8 acting actor      23 u8 game's CTB window hidden
 *     24 u32 acting targets     28 u16 acting command   30 u8 battlers B
 *     31 u8 turns per list T    32 u16 overkills        34 u16 gear rows G
 *     36 u32 overkill AP bonus  40 u8 battler bytes (104) 41 u8 characters C
 *     42 u8 gear names in kana  43 u8 gear row bytes (8) 44 u32 CTB window's marked actors
 *     48 u8 window rows W     49 u8 (lane B49) 0x80 | the target window's keys, g_BtlPadOrientation
 *        (MsBattleCursorType): 0 Up/Down walk the side (Up back), 1 Down back, 2 Left/Right walk it
 *        (Right back), 3 Left back; the other pair swaps the side. 0 from an older library: not known
 *     50 u8 under water (lane R8; 0 from an older library): 0x80 | bits, read in and out of
 *        battles: 1 the battle is under water (MsBattleWater), 2 the field's flag
 *        (g_AtelInWater: the map's, or the camera below the water level), 4 the save event's
 *        "in water" byte (+0x28), 8 the save event's map flag (+0x29)
 *     51 u8 party swap status (lane B85; 0 from an older library): 0x80 | code for the choosing
 *        actor: 0 allowed, 1 no reserve, 2 forbidden by battle, 3 aeon active, 4 unavailable
 *   version 3 on (lane B21), the open command list (g_BtlActionDepth's record):
 *     52 u8 list open           53 i8 level             54 u8 kind (1 target)  55 u8 window kind
 *     56 u8 actor               57 u8 columns (Down moves this many entries, Right one)
 *     58 u8 rows shown          59 u8 number part (2 item count, 4 MP, 5 HP, 6 MP; 0 none)
 *     60 i16 first entry shown  62 i16 cursor           64 u16 cells L         66 u8 cell bytes (12)
 *     67 u8 the page the list is under (lane B28): level 1's window kind (0xc the left page,
 *        0xd the right one, another a main page command's list), 0 at the main page
 *   version 4 on (lane B80), the gear comparison while a Weapon or Armor list is open:
 *     68 u8 1: the comparison block follows the cells   69 u8 its bytes (44)   70 u8 piece bytes (20)
 *     71 u8 reserve members R (version 6 on, lane B85; 0 in v4/v5 or when none; records follow target masks)
 *   version 5 on (lane B92), the game's live target lists (TOBtlMakeTargetTargetBit):
 *     72 u8 party target entries P (0..=20, 0x0133d17c)
 *     73 u8 monster target entries M (0..=8, 0x0133d1d0)
 *     74 u8 target group mode (0x0133d0e0: 0 single/ordered, 1 group, 2 whole side, 3 self)
 *     75 u8 flags: bit 0 target lists valid (active combat & target pick open, kind == 1),
 *        bit 1 battle active (STATUS == 1; 0 while ending or outside battle)
 *   B battlers (104 bytes; a reader takes byte 40's size, so the fields after 54 are optional)
 *      0 u8 index (0..0x13 party and aeons, 0x14.. monsters)
 *      1 u8 flags: 1 in the order, 2 KO, 4 haste, 8 slow, 0x10 shown, 0x20 stone, 0x40 enemy limit bar shown,
 *        0x80 not a combat target (lane B292/B334: STAT_CURSOR +0xdd9 == 0, empty monster slot 0xffff, or monster STAT_EVENT_CHR +0xddd != 0)
 *      2 u8 CTB icon kind        3 u8 CTB icon number (the game's A, B, C)
 *      4 u16 id                  6 i16 field character slot (snapshot Actor.slot)
 *      8 u8 CTB                  9 u8 name bytes        10 u8 ticks per action rank
 *     11 u8 extra flags (lane B320/B328; 0 from an older library): bit 0 overkill flag (+0xf5f),
 *        bit 1 overkill threshold spent (+0x5a4 > 0 && +0xf60 <= 0 && !NO_OVERKILL),
 *        bit 2 hidden from Sensor (MsMenuCheckChrLook == 0: +0x5b8 bit 3 and MENU_LOOK == 0)
 *     12 u8[40] name, the game's encoding (ffxu_decode_text)
 *     52 u8 Overdrive gauge      53 u8 the gauge's full mark
 *     54 u8 MsCheckLeftWindow (party): 1 a Trigger Command on offer, 2 an Overdrive it can pay;
 *        4 its right page lists a command (Right on the main page opens it; lane B28)
 *     55 u8 1: the head point below is set (lane B28)
 *     56 f32[3] its model's head: optional position 1 (Ch_OptposGet(chr, 1), as
 *        MsGetChrHeadPos reads it), field space (y down)
 *     68 f32 the height of its feet (y of the bottom position, chr +0x694)
 *     72 u64 status_mask (lane B272): bits 0..11 +0x606 (bit 11 MsGetStatusThreat),
 *        bits 12..24 +0x608..=+0x614 nonzero duration counters, bits 25..39 +0x616 extra status bits
 *     80 i32 overkill_threshold (lane B328): monster +0x5a4 (0 under NO_OVERKILL, <= 0, or party)
 *     84 i32 overkill_left (lane B328): monster +0xf60 clamped >= 0 (0 once spent, under NO_OVERKILL, or party)
 *     88 u8 doom_counter (lane B375): actor +0x5c8 (STAT_DEATH_SENTENCE_COUNT)
 *     89 u8 doom_counter_init (lane B375): actor +0x5c9 (STAT_DEATH_SENTENCE_START)
 *     90 u8[13] status_counters (lane B375): actor +0x608..=+0x614 (Sleep..Slow; 0 off, 1..=253 finite, 254/255 forever)
 *    103 u8 padding (0)
 *   T turns as they stand, then T with the menu command applied (4 bytes):
 *      0 u8 actor (0xff none)    2 u16 CTB then (ticks to the turn)
 *   C characters (12 bytes)
 *      0 i32 AP the sphere level takes   4 u32 AP toward it
 *      8 u8 levels available             9 u8 levels spent
 *   W rows of the game's own CTB window as it last arranged them (4 bytes, as
 *   a turn): what the game itself lists, to check a front end's list against
 *   G rows of the gear held, as the results screen's exchange lists them (8
 *   bytes; none unless that screen is open and the spoils don't fit):
 *      0 u16 id (0x5000 + slot)  2 u16 name record      4 u8 in use (0: a free slot)
 *      5 u8 flags                6 u8 owner             7 u8 worn by (0xff nobody)
 *   A row's name: ffxu_weapon_name(name record | owner << 16 | kana << 24).
 *   L cells of the open list (12 bytes; a reader takes byte 66's size, 8 before lane B28):
 *      0 u16 id (0xff an empty cell)  2 i8 TOCheckBtlCommandUse (below 0 greyed, -4 not drawn)
 *      3 u8 1 has a number, 2 costs Overdrive gauge  4 u32 the number the game draws at the cell's right
 *      8 u32 a piece of gear's name record (the Weapon and Armor lists' 0x5000 + slot): name record |
 *        owner << 16 | kana << 24 | 1 << 31, for ffxu_weapon_name without bit 31; 0 for any other cell
 *   the gear comparison (lane B80; byte 68 set: the open list is a Weapon or Armor list, its cursor on a
 *   gear cell):
 *      0 u8 kind (0 weapon, 1 armour)   1 u8 1 a piece selected, 2 a piece worn, 4 the cursor is on the
 *        piece worn    2 u16 0
 *      4 the piece under the cursor, then 24 the piece the choosing character wears of that kind
 *        (ply_save +0x2d weapon, +0x2e armour); each from its g_Equipment record (20 bytes, zero when
 *        absent):
 *        0 u16 id (0x5000 + slot)   2 u8 kind (+5)   3 u8 damage formula (+8)
 *        4 u32 name record as a cell's (bit 31 set)  8 u8 power (+9)   9 u8 crit bonus (+0xa)
 *       10 u8 ability slots (+0xb)  11 u8 0         12 u16[4] auto-abilities (+0xe: 0x8000 + a_ability
 *        id, named by ffxu_kernel_name; 0xff or 0 an empty slot)
 *   P party target masks (u32 each, 0x0133d180[0..P]) then M monster target masks (u32 each,
 *   0x0133d1d4[0..M]), in the game's exact cursor order (version 5 on, when header byte 75 bit 0 set).
 *   R reserve party members (version 6 on, lane B85; byte 71 = R, last, after target masks), each 24 bytes + statuses:
 *      0 u8 actor (0..7)         1 u8 flags (1 KO, 2 stone, 4 haste, 8 slow)
 *      2 u8 Overdrive gauge      3 u8 Overdrive max
 *      4 i16 field character slot (-1 none)  6 u8 status count S   7 u8 pad (0)
 *      8 i32 hp                 12 i32 max_hp           16 i32 mp             20 i32 max_mp
 *     24 S status entries of [u8 len, bytes[len]] in raw FFX text encoding (ffxu_decode_text)
 * Actors are 0xff and commands 0xffff when there is none.
 * Returns 1 with bytes, 0 without a game. */
int32_t ffxu_battle_view(ffxu_game *g, ffxu_buf *out);
/* ffxu_battle_spoil_models (lane B107): the newest update's pending gear spoil model ids
 * (0x4000 | n, chr/wep/wNNN) from g_BtlCountsBattle (0x02310ea0: i8 count at +0xd2, eight 22-byte
 * records from +0xfe, in use at +2, model at +0xc), filled as monsters die so the results screen can
 * import the models ahead. Writes up to 8 u16s to out (cap must be at least 8). Returns how many
 * (0 outside a battle or without a game), -1 when out is null or cap is below 8. Kept out of
 * ffxu_battle_view's bytes so its header and tail stay other lanes'. */
int32_t ffxu_battle_spoil_models(ffxu_game *g, uint16_t *out, uint32_t cap);
/* ffxu_battle_reserve_gear (lane B284): the equipped weapon and armour model ids (0x4000 | n,
 * chr/wep/wNNN; 0 none) of every reserve member eligible for Change, read as the party picker reads
 * them (ply_save[c] +0x2d/+0x2e -> MsGetSaveWeapon record, model at +0xc). The game loads no gear
 * actors for a member who starts a battle in reserve, so the switch portraits load these models.
 * Writes 16 u16s to out (cap must be at least 16): out[2c] the weapon and out[2c + 1] the armour of
 * character c (0..7), 0 for a character not in reserve. Returns how many reserve members (0 outside
 * a battle or without a game), -1 when out is null or cap is below 16. Kept out of ffxu_battle_view's
 * bytes. */
int32_t ffxu_battle_reserve_gear(ffxu_game *g, uint16_t *out, uint32_t cap);
/* ffxu_battle_aeons (lane B189): the aeons of the open Summon list (its cells battler indices 8..17
 * or 0x30ff for the Magus Sisters, expanded to 15..17; Summon and Grand Summon) with what FFXU's preview card shows, read from each aeon's battle actor
 * (MsSetRamChrData fills all 18 at the battle's start), its status window's command lists
 * (MenuSummon_BuildCommandList's rule) and menu text 11's captions. Read-only. Little-endian:
 *    0 u32 magic "FXAE"   4 u16 version (1)   6 u16 record size R (40)   8 u32 update
 *   12 u8 aeons A (0 outside a summon list)   13 u8 labels L (10)   14 u16 0
 *   16 L labels, each u8 length + that many bytes of game text (no codes): the eight stats
 *      (strength, defence, magic, magic defence, agility, luck, evasion, accuracy), then the two
 *      command lists' captions (TOMenuGetStatusMes 0x15, 0x16)
 *   then A records of R bytes, each followed by its C + O u16 command ids:
 *      0 u8 battler index   1 u8 flags (1 joined, 2 KO, 4 in the battle now)
 *      2 u8 Overdrive mode (+0x5bb; the game names none for aeons)   3 u8 gauge   4 u8 full gauge
 *      5 u8 C, commands (groups 1, 3, 4, 5)   6 u8 O, overdrives (group 2)   7 u8 0
 *      8 i32 HP  12 i32 max HP  16 i32 MP  20 i32 max MP   24 u8[8] stats (+0x5a8..)
 *     32 i16 field slot (-1: not summoned)   34 u16 model id (+8)   36 u32 0
 * Returns 1 with bytes, 0 without a game. The bytes stay valid until the next call. */
int32_t ffxu_battle_aeons(ffxu_game *g, ffxu_buf *out);
/* ffxu_battle_end_gear (lane B182): the battle results screen's gear won, with what each piece is, as
 * 24-byte records (as many as fit in cap bytes, at most 6), little-endian:
 *      0 u16 id (MsGetSaveWeapon's, 0x7000 + i)   2 u16 w_name record   4 u8 character   5 u8 kind (1 armour)
 *      6 u8 formula   7 u8 power   8 u8 crit   9 u8 ability slots   10 4 x u16 auto-abilities (0x8000 + a_ability;
 *      0xff or 0 empty)   18 u16 0
 *     20 u32 sell price (lane B360): what the weapon shop's Sell list pays (a quarter of the piece's value, at
 *      least 1; 0 when its flags refuse), computed from arms_rate.bin loaded read-only from data/FFX_Data.vbf
 *      at boot (and refreshed if a weapon shop opens); 0xffffffff only if no price table could be loaded
 * Read at each update boundary while the screen runs (g_TkMenuMainActiveMask bit 0x20000). Returns how many
 * records, 0 while the screen is closed or without a game, -1 when out is null or cap is below 24. */
int32_t ffxu_battle_end_gear(ffxu_game *g, uint8_t *out, uint32_t cap);
/* ffxu_battle_end_held_gear (lane B386): the battle results gear-exchange's held equipment, in the same
 * 24-byte record layout as ffxu_battle_end_gear (at most 200 records). Returns how many records were written,
 * 0 while the screen is closed or equipment is not full, -1 when out is null or cap is below 24. */
int32_t ffxu_battle_end_held_gear(ffxu_game *g, uint8_t *out, uint32_t cap);
/* ffxu_battle_scene (lane B320): MsGetBattleScene (field << 16 | formation), 0 outside battle or without a game. */
uint32_t ffxu_battle_scene(ffxu_game *g);
/* ffxu_battle_gil_input (lane B374): the open battle gil window (kinds 0x15/0x16: Spare Change, Bribe,
 * Yojimbo's Pay; TOInitGilInput's block at 0x01340454) as 8 int32: window kind, command (0x3121/0x3122),
 * places, cursor place (0 = ones), gil held, most it takes, amount entered, gil left. Returns 1 with the
 * words written, 0 with no gil window open or without a game, -1 when out is null or cap is below 8. */
int32_t ffxu_battle_gil_input(ffxu_game *g, int32_t *out, uint32_t cap);
/* ffxu_battle_stolen (lane B430): the battle's steals so far, each recorded from the game's own hit
 * record as its command calculation flags it (a hook on MsCalcCommand takes what Steal and Mug wrote
 * there: flag +7 with the item +0xa and count +8, flag +0xc with the gil +0x10, attacker +2; the hit
 * frame clears the flags within an update, so reading them at the boundary missed most steals), so
 * stolen items and gil reach the results screen although the game pays them into the bag at once. The
 * records stay through the results screen (the game shows it once its battle state is gone) and end with
 * the next battle. 8-byte records, little-endian, in order:
 *      0 u8 thief (battler index)   1 u8 count (0 for gil)   2 u16 item id (0 for gil)   4 u32 gil (0 for an item)
 * Writes as many as fit in cap bytes (at most 32). Returns how many (0 without a game), -1 when out is
 * null. Kept out of ffxu_battle_view's bytes. */
int32_t ffxu_battle_stolen(ffxu_game *g, uint8_t *out, uint32_t cap);
/* A battler's name in the game's encoding, NUL-terminated (not UTF-8: decode
 * with ffxu_decode_text). Returns its byte length, 0 for none. */
int32_t ffxu_battler_name(ffxu_game *g, int32_t index, char *buf, uint32_t cap);
/* ffxu_battle_overdrive (lane B28): the Overdrive mini-game's window of the
 * newest update, read from the game's own records (docs/formats/overdrive.md);
 * the game reads the presses and applies the result itself. 208 bytes, little-endian:
 *    0 u32 magic "FXOD"        4 u16 version (3)        6 u16 bytes (208)
 *    8 u32 update             12 u8 kind (0 none, 1 Tidus's Swordplay, 2 Auron's Bushido,
 *                                         3 Lulu's Fury, 4 Wakka's Slots)
 *   13 u8 the shared timer (1 opened, 2 running)       14 i16 the window's state (1..10;
 *      Fury 1..9; Slots normalized 1 opening, 2 slide-in, 3 spinning, 4 result hold,
 *      5 slide-out, 6 finishing)
 *   16 f32 the time limit, s  20 f32 the time left, s   24 f32 the time the game shows
 *   28 i16[8] Swordplay's bar, the game's units: start, y, length, the zone's
 *      first and last point (inclusive), its width, the marker, its step a frame
 *   44 u8 the result (1 hit / the whole sequence / Slots matched when state >= 4)
 *   45 u8 Bushido: the sequence's length (at most 16)   46 i16 the buttons pressed so far
 *   48 u16[16] Bushido's buttons (pad bits: 0x1000 up, 0x2000 right, 0x4000 down,
 *      0x8000 left, 0x4 L1, 0x8 R1, 0x1 L2, 0x2 R2, 0x10 triangle, 0x20 circle,
 *      0x40 cross, 0x80 square)
 *   80 i16 Fury: the gauge    82 i16 its full width     84 u8 presses   85 u8 the level (hits)
 *   86 u8 directions so far   87 u8 control (0 keyboard: Left and Right in turn; 1 the stick)
 *   88 u8[16] the directions (4 right, 5 down, 6 left, 7 up)
 *   version 3 on (Wakka's Slots, kind == 4; all 0 for other kinds):
 *  104 u8 reel_kind (0 Element, 1 Attack, 2 Status, 3 Aurochs)
 *  105 u8 bwakk_phase (0..=4) 106 u8 active_reel (0..=3) 107 u8 matched (0 or 1)
 *  108 u8 spin_visible (0/1)  109 u8 spin_index (0..=3)  110 u8 spin_count (0..=4)
 *  111 u8 step_state (0..=4)  112 u16 magic_id           114 i16 window_x
 *  116 i32 max_vel (16.16 FP) 120 u8 result_kind         121 u8 result_hits
 *  122 u16 result_command (from g_BtlReelEntries[reel_kind] once bwakk_phase >= 3)
 *  124 3 x 28-byte reel records (offset 124 + 28 * k, k = 0..2):
 *       +0 i32 pos (16.16 FP)  +4 i32 vel (16.16 FP)      +8 i32 stop_pos (16.16 FP)
 *      +12 u8 reel_state (0 stopped, 1 accel, 2 spinning, 3 aligning, 4 bouncing)
 *      +13 u8 strip_len (0..=12) +14 i8 shimmer (-3..=3) +15 u8 center_symbol (0xff if empty)
 *      +16 u8[12] strip (symbol IDs 0..=10, unused entries 0xff)
 * Writes 208 bytes to out (cap at least 208); returns 208, 0 without a game. */
int32_t ffxu_battle_overdrive(ffxu_game *g, uint8_t *out, uint32_t cap);
/* ffxu_battle_sensor (lane B48): Sensor and Scan (Libra) state of the newest
 * update, read from the game's own rules (MsMenuCheckLook, MsMenuCheckChrLook,
 * MsMenuCheckChrLive, TOBtlCtrlInfoWin, TOBtlCtrlInfoWinMes, TOBtlDrawLibraWindow).
 * Held bytes (copy before the next call), little-endian:
 *   header (61 bytes; 52 until lane B319 added its last two words and flags byte)
 *      0 u32 magic "FXSN"        4 u16 version (1)       6 u16 header bytes (61)
 *      8 u32 update             12 u8 flags:
 *        bit 0: in_battle        bit 1: party_sensor (MsMenuCheckLook == -1, or always-on Sensor)
 *        bit 2: show_info        bit 3: show_help (MsGetSaveMenu & 0x400)
 *        bit 4: target_scanned   bit 5: target_hidden (+0x5b8 bit 3)
 *        bit 6: scan_open        bit 7: help_enabled
 *     13 u8 target_actor (0x14..=0x1b, 0xff none)
 *     14 u8 target_weak         15 u8 target_absorb     16 u8 target_immune     17 u8 target_half
 *     18 u16 target_help_len    20 i32 target_hp        24 i32 target_max_hp    28 u8 target_status_count
 *     29 u8 scan_actor          30 i16 scan_state       32 i32 scan_hp          36 i32 scan_max_hp
 *     40 u8 scan_str            41 u8 scan_mag          42 u8 scan_weak         43 u8 scan_absorb
 *     44 u8 scan_immune         45 u8 scan_half         46 u8 scan_name_len     47 u8 scan_immunity_count
 *     48 u16 scan_help_len      50 u16 reserved (0)
 *     52 i32 target_overkill    56 i32 scan_overkill   60 u8 flags2   (lane B319)
 *   Element bits: 0 Fire, 1 Ice, 2 Lightning, 3 Water.
 *   flags2 bit 0: no_overkill (NO_OVERKILL 0x0112a914 is set: no kill in this battle counts
 *   as an overkill); the other bits are 0.
 *   Overkill (lane B319): the monster's threshold (actor +0x5a4: the HP damage the action that
 *   kills it must deal in all). target_overkill is read only where the HP shows (show_info);
 *   scan_overkill is the Scan window's monster's. Each is 0 (no line) when no_overkill is set
 *   or the threshold is not positive. The version stays 1: a reader that honours the header
 *   length (6) finds the payload after all of it.
 *   Payload (all raw FFX bytes; decode with ffxu_decode_text):
 *     target_help[target_help_len]
 *     target_status_count entries of [u8 len, bytes[len]]
 *     scan_name[scan_name_len]
 *     scan_help[scan_help_len]
 *     scan_immunity_count entries of [u8 len, bytes[len]]
 * Returns 1 with bytes, 0 without a game. */
int32_t ffxu_battle_sensor(ffxu_game *g, ffxu_buf *out);
/* Enables (1) or disables (0, default) always-on Sensor (lane B281; display-only,
 * nothing written to game memory). Safe with NULL g. */
void ffxu_set_always_sensor(ffxu_game *g, int32_t enabled);
/* Returns 1 when always-on Sensor is enabled, 0 when disabled (default). */
int32_t ffxu_always_sensor(void);

/* Lane B432 (smart-autobattle, API 31): held bytes ("FXAB", copy before next call).
 * The record is only refreshed while an API 31 mod runs (ffxu_autobattle_set_wanted) or a
 * takeover is on; with the game's auto battle off and no takeover the command list and the
 * reserve are empty. A window left open with no decision for 300 game updates (no hold) is
 * given to the game's own auto battle until it changes.
 *   header (28 bytes):
 *     0 u32 magic "FXAB"   4 u16 version (1)   6 u16 header_bytes (28)
 *     8 u32 update        12 u32 turn_seq     16 u8 flags
 *       (bit 0 in_battle, 1 auto_battle, 2 override_active, 3 turn_ready, 4 command_missed, 5 in_flight, 6 swap_allowed)
 *    17 u8 actor (0..17, 0xff none)  18 i8 depth  19 u8 window_kind
 *    20 u8 enemy_count    21 u8 ctb_count     22 u16 cmd_count
 *    24 u8 reserve_count  25 u8 actor_str     26 u8 actor_mag
 *    27 u8 party_thief (bit 0 an active member who can act now has Steal/Mug, bit 1 any active
 *         member has one; 0 outside a takeover's command window)
 *   enemies (enemy_count * 14 bytes):
 *     0 u8 index, 1 u8 traits (0 flying, 1 armored, 2 stealable, 3 chest m211), 2 u16 monster_id,
 *     4 u8 evasion, 5 u8 steal_count, 6 u8 steal_chance,
 *     7 u8 weak, 8 u8 absorb, 9 u8 immune, 10 u8 half, 11 u8 reserved, 12 u16 steal_common
 *   ctb (ctb_count * 4 bytes): 0 u8 actor, 1 u8 reserved, 2 u16 ticks
 *   commands (cmd_count * 12 bytes):
 *     0 u16 id, 2 u16 parent_id, 4 u8 window_kind,
 *     5 u8 flags (0 usable, 1 item, 2 overdrive, 3 defend, 4 steal, 5 multi, 6 damaging, 7 heal),
 *     6 u16 mp_cost, 8 u16 item_count, 10 u8 power, 11 u8 formula
 *   reserve (reserve_count * 4 bytes):
 *     0 u8 index, 1 u8 flags (0 dead, 1 stone, 2 can_act, 3 can_steal, 4 can_mug), 2 u8 hp_pct, 3 u8 reserved */
int32_t ffxu_autobattle_state(ffxu_game *g, ffxu_buf *out);
int32_t ffxu_autobattle_set_override(ffxu_game *g, int32_t on);
/* Submits one decision for turn_seq. mode: 0 fallback (the game's own pick), 1 defend,
 * 2 command (parent_id 0 = main menu, else the submenu id; cmd_id; target_actor, 0xff = the
 * game's target), 3 swap in reserve member target_actor (0..8). 1 accepted; 0 rejected
 * (stale turn, duplicate, turn given up, no takeover); -1 without game. */
int32_t ffxu_autobattle_submit(
    ffxu_game *g, uint32_t turn_seq, uint32_t actor, uint32_t mode,
    uint32_t parent_id, uint32_t cmd_id, uint32_t target_actor);
/* The owner holds the open turn itself (Pause): suspends the 300-update decision watchdog.
 * Cleared with the takeover. Always returns 1. */
int32_t ffxu_autobattle_set_hold(ffxu_game *g, int32_t on);
/* An API 31 mod is running (1) or none is (0): with none the record is not refreshed and a
 * takeover is released. Always returns 1. */
int32_t ffxu_autobattle_set_wanted(ffxu_game *g, int32_t on);

#endif
