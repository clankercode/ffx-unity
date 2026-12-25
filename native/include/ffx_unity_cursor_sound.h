#ifndef FFX_UNITY_CURSOR_SOUND_H
#define FFX_UNITY_CURSOR_SOUND_H

/* Included by ffx_unity.h. Lane B476 (menu-cursor-sound): the game's menu
 * cursor sound, counted, and kept to one per move the player makes when FFXU
 * walks the game's cursor for them
 * (native/ffx-unity-core/src/cursor_sound.rs).
 *
 * The rule: the first tap of a walk FFXU makes for the player keeps the game's
 * cursor sound; the walk's other taps are fed quiet, and while such a tap is
 * being fed the game's cursor sound (SE 1; 0x47 in the airship's list) is not
 * queued to its FMOD thread.
 * Nothing else changes: other sounds, and every cursor sound the player's own
 * key presses make. A window that is open when the game stops is closed
 * with it. */

/* Lane B476: from now, the game's cursor sound is not started for the next
 * few game updates: FFXU has begun to feed a tap that is an extra one of a
 * walk it makes for the player. The window ends by itself, whether or not
 * FFXU says anything more, so nothing stays muted. Safe with NULL g. */
void ffxu_cursor_sound_quiet(ffxu_game *g);

/* Lane B476: since the game started, the cursor sounds queued (played), the
 * ones not queued inside a quiet window (dropped), and the quiet windows
 * asked. Each pointer may be NULL. Safe with NULL g. */
void ffxu_cursor_sound_stats(ffxu_game *g, uint32_t *played, uint32_t *dropped, uint32_t *asks);

#endif
