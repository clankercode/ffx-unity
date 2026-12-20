#ifndef FFX_UNITY_MSG_SKIP_H
#define FFX_UNITY_MSG_SKIP_H

/* Included by ffx_unity.h. Lane B98 (msg-skip): fast dismiss of unvoiced
 * field dialogue lines (native/ffx-unity-core/src/msg_skip.rs).
 *
 * The rule: unvoiced field dialogue lines whose text crawl locks confirm input
 * can be dismissed after 1/10 of the game's lock in game ticks (scaling with
 * game speed), with a 0.15 s real-time floor so an instant double press cannot
 * skip two lines. A confirm press inside the lock finishes the text crawl
 * without closing the window. Voiced lines, timed captions, choice windows,
 * number entry, tutorials, battle messages, and Classic mode are untouched;
 * with no confirm press nothing changes. */

/* Sets fast message skip on (1, default: Fast 1/10) or off (0, Classic: the
 * game's own lock). Safe with NULL g. */
void ffxu_set_message_skip(ffxu_game *g, int32_t fast);

/* Review B294 + lane B344: FFXU's cutscene skip runs (1) or not (0). While it does the per-page lock on unvoiced
 * talk boxes is waived and the native pacer presses Confirm. Safe with NULL g. */
void ffxu_set_cutscene_skip_active(ffxu_game *g, int32_t active);

/* Lane B307 + B311: voiced line's x1 duration in ms (capped at 4000) for window 0..7; -1 unvoiced/inactive,
 * 0 voice still playing, above 0 once its voice has ended (lane B582: that end is passed through at once at every
 * game speed; this only reports the line's time). With closed == 0 reads only the active slot; with closed != 0
 * reads the outgoing closed/turned slot (cleared on room change and save load). Safe with NULL g. */
int32_t ffxu_message_voice_x1_ms(ffxu_game *g, uint32_t window, int32_t closed);

/* Lane B344: while the cutscene skip runs, the native pacer presses Confirm (Enter) on a waiting plain field line every
 * other game update and never on an update a choice or number entry is open. Presses since the running (or last)
 * skip started; and 1 when a choice or number entry was open on the last update the skip ran. Safe with NULL g. */
uint32_t ffxu_cutscene_skip_presses(ffxu_game *g);
int32_t ffxu_cutscene_skip_choice_seen(ffxu_game *g);
/* Lane B344 review: 1 while FFXU's skip sees a movie or an FFXU screen owning input; the pacer then never presses. */
void ffxu_set_cutscene_skip_ui_hold(ffxu_game *g, int32_t hold);

#endif
