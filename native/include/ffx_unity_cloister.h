#ifndef FFX_UNITY_CLOISTER_H
#define FFX_UNITY_CLOISTER_H

/* Lane B33 (cloister-skip): Cloister of Trials skip record and requests.
 *
 * ffxu_cloister_state writes a 64-byte little-endian record:
 *   0..4   magic "FXCL"
 *   4..6   u16 version (1)
 *   6..8   u16 bytes (64)
 *   8..12  u32 update
 *   12     u8  trial_id (0 none, 1 Besaid, 2 Kilika, 3 Djose, 4 Macalania, 5 Bevelle, 6 Zanarkand)
 *   13     u8  unfinished (0/1)
 *   14     u8  has_chest (0/1)
 *   15     u8  chest_open (0/1)
 *   16     u8  safe_now (0/1)
 *   17     u8  skip_state (0 idle, 1 opening chest, 2 stepping, 3 fallback, 4 done, 5 stopped)
 *   18     u8  stop_reason (0 none, 1 choice, 2 battle, 3 chest timeout, 4 timeout, 5 cancelled, 6 unsafe, 7 left the room first)
 *   19     u8  flags (bit 0 prize_taken, 1 used_fallback, 2 chest_in_flight, 3 chest_timed_out,
 *                     4 player_control, 5 any_msg_open, 6 choice_open, 7 room_flag_open)
 *   20..22 u16 room (g_SaveData +0)
 *   22..24 u16 map (g_CurrentMapNo)
 *   24..26 u16 story (g_SaveScenario)
 *   26..28 u16 started_room
 *   28     u8  step_index
 *   29     u8  step_count
 *   30     u8  chest_bits (raw g_SaveData + 0xc5c)
 *   31     reserved
 *   32..36 u32 visit
 *   36..40 u32 vcount
 *   40..64 reserved
 */
int32_t ffxu_cloister_state(ffxu_game *g, uint8_t *out, uint32_t cap);
int32_t ffxu_cloister_start(ffxu_game *g, int32_t take_prize);
int32_t ffxu_cloister_cancel(ffxu_game *g);
int32_t ffxu_cloister_clear(ffxu_game *g);

#endif
