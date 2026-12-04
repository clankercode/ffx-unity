#ifndef FFX_UNITY_PICKUPS_H
#define FFX_UNITY_PICKUPS_H

/* Included by ffx_unity.h. Lane B16 (pickup-toasts): what a chest or another
 * single "Obtained X!" field pickup gives, and the close of its message
 * window through the game's own path (native/ffx-unity-core/src/abi/pickups.rs).
 *
 * The rule: the game's field reward native gives the treasure
 * (MsFieldItemGet), takes its window's text from the battle end texts
 * (TkBtlEndGetText 0x4016-0x401a, 0x401d) and opens the window
 * (Native_MsgOpen), all in one update. Only that window is claimed; no
 * window is matched by its text. */

/* Toasts on (1) or off (0, the game's window and wait unchanged; the default).
 * Off, claims are still reported (toast flag clear) and nothing is closed; a
 * window whose close was already queued stays hidden while it closes. */
void ffxu_set_pickup_toasts(ffxu_game *g, int32_t on);

/* Claims since the last call, held (copy before the next call on g); 1 when
 * nonempty, 0 when none, -1 when a close could not be queued (the claims are
 * still in *out, and the close is asked again at the next call). With toasts on,
 * a call also queues the pending claim's close for the next frame boundary
 * (Msg_CloseWindow, what the confirm press makes the script's wait call).
 * Call it every frame: a claim not taken within 60 updates gives its window
 * back to the game (drawn, waiting for the press) and loses its toast flag.
 * Each claim, little-endian, padded to 4 bytes:
 *    0 u32 update the window opened in (its snapshot is update + 1)
 *    4 u8  kind: 0 gil, 2 item, 5 equipment, 10 key item
 *    5 u8  message window (0..7)
 *    6 u8  flags: 1 toast (a field window the core hides and closes; clear
 *          for one left to the game, which then gets no toast), 2 equipment
 *          inventory full (the game's discard menu follows)
 *    7 u8  name bytes N (the game's encoding; decode with ffxu_decode_text)
 *    8 u32 id: item 0x2000+i, key item 0xa000+i, equipment
 *          name | owner << 16 | kana << 24 (as ffxu_weapon_name takes it), gil 0
 *   12 u32 count: items, or the gil
 *   16 u16 treasure (takara index)   18 u16 0
 *   20 N bytes name */
int32_t ffxu_pickups(ffxu_game *g, ffxu_buf *out);

/* The message windows the toasts replace in the snapshot of update `update`,
 * as bits (bit i: window i of the field bank): from the snapshot after the
 * window opened until the first one in which its record no longer shows the
 * pickup's message (closing, closed or reused). Draw none of them. */
uint32_t ffxu_pickup_hidden(ffxu_game *g, uint32_t update);

/* Self-checks: ask worker `worker` of the running event for its talk entry,
 * as a confirm press next to it does (a boundary job). 1 when asked. */
int32_t ffxu_pickup_test_talk(ffxu_game *g, int32_t worker);

#endif
