#ifndef FFX_UNITY_NAME_ENTRY_H
#define FFX_UNITY_NAME_ENTRY_H

/* Included by ffx_unity.h. Name-entry screen bridge (menu slot 0xe,
 * MenuNameEntry_WindowCtrl_008c3580 / MenuNameEntry_Commit).
 *
 * When the game opens its name-entry screen (Tidus, an aeon, or the airship
 * password) and reaches input state 4, ffxu_name_entry_seq returns a nonzero
 * session number (zero-allocation poll). Unity fetches the session metadata
 * once via ffxu_name_entry_info (target, max_chars, max_bytes, prompt,
 * default_name, current_name, and the allowed key pages from the game's own
 * key tables, one glyph per key; the CJK airship password's rows included) and submits the chosen UTF-8 text via ffxu_name_entry_submit.
 * Submission validates against the game's length and character rules, falls
 * back to the default name when blank for character targets, writes the
 * tokenized 4-byte entries into g_TkMenuItemKeyUse, plays the confirm sound,
 * and transitions the window to state 5 so MenuNameEntry_Commit writes the
 * name, sets the default-match flag, unlocks aeon achievements, chains the
 * Magus Sisters (targets 15..=17), and closes the screen cleanly. */

/* Nonzero monotonically increasing session id while the game's name-entry
 * window is open in input state 4; 0 otherwise. Lock-free and safe to poll
 * every frame on the Unity main thread. */
uint32_t ffxu_name_entry_seq(ffxu_game *g);

/* UTF-8 JSON describing the active name-entry session, held on g (copy before
 * the next ffxu_* call on g). Returns 1 when active, 0 when inactive or out is
 * NULL. */
int32_t ffxu_name_entry_info(ffxu_game *g, ffxu_buf *out);

/* Validates name_utf8 against session seq's rules (the seq from
 * ffxu_name_entry_seq / info) and queues the game-thread commit at the next
 * frame boundary. A seq that is not the open session is refused, so a late
 * submit never lands on a later naming. For character targets (target >= 0),
 * an empty or whitespace-only string, or the default name itself, commits the
 * default's own tokens. Returns 1 when accepted and queued, or -1 on
 * validation or state error (error text written to err when it fits). */
int32_t ffxu_name_entry_submit(ffxu_game *g, uint32_t seq, const char *name_utf8, char *err, uint32_t err_cap);

#endif
