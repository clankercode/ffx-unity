#ifndef FFX_UNITY_H
#define FFX_UNITY_H
#include <stdint.h>

/* ABI v3. The library owns only one live game per process. All calls except
 * audio_pull and the pre-game setup API are Unity main-thread-only.
 * Stop the audio callback before calling stop. Calling stop consumes a non-NULL g, even if it times out.
 * Struct arguments/results are passed by pointer; input strings are UTF-8 and
 * NUL-terminated. Boolean inputs and outputs use int32_t (0 or 1).
 * Text results return the UTF-8 byte length excluding NUL (also when buf is
 * null or cap is insufficient). Allocate at least length + 1. On error the
 * result is negative and error text is NUL-terminated when it fits.
 * Held buffers are read-only and valid until the next ffxu_* call on g
 * (audio_pull excepted); copy them before that call. Lengths are bytes, not
 * element counts. No memory returned by the ABI may be freed by the caller. */
#ifdef __cplusplus
extern "C" {
#endif

typedef struct ffxu_game ffxu_game;
typedef struct ffxu_buf { const uint8_t *ptr; uint32_t len; } ffxu_buf;

#include "ffx_unity_core.h"
#include "ffx_unity_classic.h"
#include "ffx_unity_media.h"
#include "ffx_unity_flash.h"
#include "ffx_unity_fx.h"
#include "ffx_unity_battle.h"
#include "ffx_unity_diagnostics.h"
#include "ffx_unity_map.h"
#include "ffx_unity_texanim.h"
#include "ffx_unity_screen.h"
#include "ffx_unity_parts.h"
#include "ffx_unity_vfx_actors.h"
#include "ffx_unity_mesh_matrices.h"
#include "ffx_unity_actor_hsv.h"
#include "ffx_unity_pickups.h"
#include "ffx_unity_msg_skip.h"
#include "ffx_unity_cursor_sound.h"
#include "ffx_unity_game_menu.h"
#include "ffx_unity_ap_share.h"
#include "ffx_unity_cheats.h"
#include "ffx_unity_save_editor.h"
#include "ffx_unity_soundtrack.h"
#include "ffx_unity_ability_curator.h"
#include "ffx_unity_name_entry.h"
#include "ffx_unity_cloister.h"
#include "ffx_unity_heading.h"
#include "ffx_unity_player_gait.h"
#include "ffx_unity_battle_cameras.h"
#include "ffx_unity_atel.h"
#include "ffx_unity_talk.h"
#include "ffx_unity_shop.h"
#include "ffx_unity_arena.h"
#include "ffx_unity_formation.h"
#include "ffx_unity_equipment.h"
#include "ffx_unity_party_picker.h"
#include "ffx_unity_items.h"
#include "ffx_unity_abilities.h"
#include "ffx_unity_extra_menus.h"
#include "ffx_unity_status_overdrive.h"
#include "ffx_unity_mods.h"
#include "ffx_unity_enemy_editor.h"
#include "ffx_unity_editors.h"

/* Pre-game setup: safe on a worker. Optional callback runs synchronously on the
 * calling thread (1 archive, 2 SHA-256 bytes, 3 disk space, 4 files imported; total=0 unknown).
 * Calls return 1 with a UTF-8 JSON result held on the caller thread, or 0 on an
 * ABI failure. Copy the result before the next buffer call on that thread. */
typedef void (*ffxu_setup_progress)(uint32_t stage, uint64_t done, uint64_t total);
int32_t ffxu_game_check(const char *game, const char *cache, ffxu_setup_progress progress, ffxu_buf *out);
int32_t ffxu_setup_import_all(const char *game, const char *cache, ffxu_setup_progress progress, ffxu_buf *out);
int32_t ffxu_setup_classic_open(const char *game, const char *cache, ffxu_buf *out);

/* Monotonic per classic archive; output_bytes includes existing cache hits. */
int32_t ffxu_classic_progress(uint64_t *requested, uint64_t *finished, uint64_t *output_bytes);

/* The latest classic imports (at most 256, oldest first) as a UTF-8 JSON array of
 * {"seq","kind","name","state"} rows; state is asked, running, done or failed. Safe on
 * any thread; returns 1, or 0 when out is NULL. Copy the result before the next buffer call. */
int32_t ffxu_classic_recent(ffxu_buf *out);

#ifdef __cplusplus
}
#endif
#endif
