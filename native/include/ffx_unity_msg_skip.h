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

#endif
