#include "ffx_unity.h"
#include "ffx_unity_blitz.h"
#include <string.h>

int ffxu_c_smoke(void) {
    char buf[512];
    const int32_t n = ffxu_version(NULL, 0);
    if (ffxu_abi_version() != 3 || n < 1 || n >= (int32_t)sizeof buf) return 1;
    if (ffxu_version(buf, sizeof buf) != n || strlen(buf) != (size_t)n) return 2;
    if (!strstr(buf, "state_api_version")) return 3;
    if (ffxu_start(NULL, NULL, buf, sizeof buf) != NULL || !*buf) return 4;
    /* lane R1: no hooks, events or owners without a game */
    ffxu_buf held = { (const uint8_t *)buf, 1 };
    if (ffxu_fx_hooks() != 0 || ffxu_fx_events(NULL, &held) != 0) return 5;
    if (ffxu_fx_owned_update() != -1) return 7;
    /* lane B408: the FPS HUD's ticks counter refuses a null game like its update twin */
    if (ffxu_snapshot_tick(NULL) != -1) return 38;
    if (ffxu_fx_draw_owners(NULL, 1, &held) != 0 || ffxu_fx_events(NULL, NULL) != 0) return 6;
    /* lane B110: field-effect cull bypass starts at 0 and toggles safely */
    ffxu_fx_set_cull_bypass(1);
    ffxu_fx_set_cull_bypass(0);
    if (ffxu_fx_cull_bypassed() != 0) return 10;
    /* lane B393: own-camera VFX view matrix toggles safely without a game */
    const float ident[16] = { 1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1 };
    ffxu_fx_set_own_camera(1, ident);
    ffxu_fx_set_own_camera(1, NULL);
    ffxu_fx_set_own_camera(0, NULL);
    if (ffxu_fx_own_camera_applied() != 0) return 37;
    /* lane B354: no RWTT state without a game or null out */
    if (ffxu_fx_rwtt(NULL, &held) != 0 || ffxu_fx_rwtt(NULL, NULL) != 0) return 36;
    /* AP share: disabled by default and toggles safely without a game */
    if (ffxu_ap_share() != 0) return 24;
    ffxu_set_ap_share(NULL, 1);
    if (ffxu_ap_share() != 1) return 25;
    ffxu_set_ap_share(NULL, 0);
    if (ffxu_ap_share() != 0) return 26;
    /* lane B281: always-on Sensor disabled by default and toggles safely without a game */
    if (ffxu_always_sensor() != 0) return 33;
    ffxu_set_always_sensor(NULL, 1);
    if (ffxu_always_sensor() != 1) return 34;
    ffxu_set_always_sensor(NULL, 0);
    if (ffxu_always_sensor() != 0) return 35;
    /* lane B10: no name and no battle view without a game */
    if (ffxu_battler_name(NULL, 0, buf, sizeof buf) >= 0 || !*buf) return 7;
    ffxu_buf view = { (const uint8_t *)buf, 1 };
    if (ffxu_battle_view(NULL, &view) != 0 || view.ptr != NULL || view.len != 0) return 8;
    /* lane B66: map-jump check refuses NULL handle */
    if (ffxu_map_jump_check(NULL, 70, 0, buf, sizeof buf) >= 0 || !*buf) return 9;
    /* lane B102: no shop state without a game */
    ffxu_buf shop = { (const uint8_t *)buf, 1 };
    if (ffxu_shop_state(NULL, &shop) != 0 || shop.ptr != NULL || shop.len != 0) return 10;
    /* lane B117: no formation state without a game */
    uint8_t formation[192];
    if (ffxu_formation_state(NULL, formation, sizeof formation) != 0) return 11;
    if (ffxu_formation_state(NULL, NULL, sizeof formation) != 0) return 12;
    /* lane B150: no party-picker state without a game, null buffer or short cap */
    uint8_t picker[64];
    if (ffxu_party_picker_state(NULL, picker, sizeof picker) != 0) return 13;
    if (ffxu_party_picker_state(NULL, NULL, sizeof picker) != 0) return 14;
    if (ffxu_party_picker_state(NULL, picker, 63) != 0) return 15;
    /* lane B151: no items state without a game */
    ffxu_buf items = { (const uint8_t *)buf, 1 };
    if (ffxu_items_state(NULL, &items) != 0 || items.ptr != NULL || items.len != 0) return 16;
    if (ffxu_items_state(NULL, NULL) != 0) return 17;
    /* lane B153: no equipment state without a game */
    ffxu_buf equip = { (const uint8_t *)buf, 1 };
    if (ffxu_equipment_state(NULL, &equip) != 0 || equip.ptr != NULL || equip.len != 0) return 18;
    if (ffxu_equipment_state(NULL, NULL) != 0) return 19;
    /* lane B162: no status or overdrive page state without a game */
    ffxu_buf st = { (const uint8_t *)buf, 1 };
    if (ffxu_status_state(NULL, &st) != 0 || st.ptr != NULL || st.len != 0) return 20;
    if (ffxu_status_state(NULL, NULL) != 0) return 21;
    ffxu_buf od = { (const uint8_t *)buf, 1 };
    if (ffxu_overdrive_menu_state(NULL, &od) != 0 || od.ptr != NULL || od.len != 0) return 22;
    if (ffxu_overdrive_menu_state(NULL, NULL) != 0) return 23;
    /* Direct character/aeon rename: no catalog and refuses NULL game */
    ffxu_buf rcat = { (const uint8_t *)buf, 1 };
    if (ffxu_char_rename_seq(NULL) != 0) return 27;
    if (ffxu_char_rename_refresh(NULL) != 0) return 28;
    if (ffxu_char_rename_catalog(NULL, &rcat) != 0 || rcat.ptr != NULL || rcat.len != 0) return 29;
    if (ffxu_char_rename_catalog(NULL, NULL) != 0) return 30;
    if (ffxu_char_rename_apply(NULL, 0, "Tidus", buf, sizeof buf) >= 0 || !*buf) return 31;
    /* review B208: cloth params take the game handle first (as the header says); a NULL name is refused */
    if (ffxu_classic_cloth_params(NULL, NULL, buf, sizeof buf) >= 0 || !*buf) return 32;
    /* lane B302: no archive opened in smoke test, so FFX2_Data.vbf check returns 0 cleanly */
    if (ffxu_classic_has_x2_archive() != 0) return 33;
    /* lane B320: battle scene returns 0 without a game */
    if (ffxu_battle_scene(NULL) != 0) return 36;
    /* API 25 (blitz-scorers-cheat): competition scorers, goal writer and its result refuse NULL / short buffers */
    if (ffxu_blitz_competition_scorers(NULL, 0, (uint8_t *)buf, sizeof buf) != 0) return 41;
    if (ffxu_blitz_competition_scorers(NULL, 1, (uint8_t *)buf, 8) != 0) return 42;
    if (ffxu_set_blitz_goals(NULL, 1, 0, 0) != 0) return 43;
    if (ffxu_set_blitz_goals_result(NULL, 1, buf, sizeof buf) != 0) return 44;
    /* lane B410: extra menus record (v3, 3300 bytes) returns 0 without a game, null buf or short cap */
    uint8_t extra_menus[3300];
    if (ffxu_extra_menus_state(NULL, extra_menus, sizeof extra_menus) != 0) return 38;
    if (ffxu_extra_menus_state(NULL, NULL, sizeof extra_menus) != 0) return 39;
    if (ffxu_extra_menus_state(NULL, extra_menus, sizeof extra_menus - 1) != 0) return 40;
    /* lane B416: save editor refuses NULL game without writing */
    if (ffxu_save_editor_state(NULL, "party", buf, sizeof buf) != -1) return 45;
    if (ffxu_save_editor_apply(NULL, "{\"op\":\"set_party_join\",\"chr\":0,\"can_join\":true}") != 0) return 46;
    if (ffxu_save_editor_result(NULL, 1, buf, sizeof buf) != -1) return 47;
    /* lane menu-instant-select: no game, no menu, nothing selected */
    ffxu_game_menu menu = { 9, 9, 9, 9, 9, 9, 9 };
    if (sizeof menu != 28 || ffxu_game_menu_state(NULL, &menu) != 0 || menu.kind != FFXU_GAME_MENU_NONE) return 48;
    if (ffxu_game_menu_select(NULL, FFXU_GAME_MENU_AIRSHIP_LIST, 1, 1) != 0) return 49;
    if (ffxu_game_menu_select_result(NULL, 1, buf, sizeof buf) != -2) return 50;
    /* lane mp-scene-actors: no game, nobody to lend */
    ffxu_actor_pose pose = { 0 };
    ffxu_scene_actors actors = { 9, 9, 9, 9 };
    ffxu_scene_actor lent = { 9, 9, 9 };
    if (sizeof pose != 48 || sizeof actors != 16 || sizeof lent != 12) return 51;
    if (ffxu_scene_actor_borrow(NULL, 2, 0x2017) != 0 || ffxu_scene_actor_pose(NULL, &pose) != 0) return 52;
    if (ffxu_scene_actor_release(NULL, 2) != 0 || ffxu_scene_actors_release_all(NULL, 1) != 0) return 53;
    if (ffxu_scene_leader_hide(NULL, 1) != 0 || ffxu_scene_actors_beat(NULL) != 0) return 54;
    if (ffxu_scene_actors_state(NULL, &actors, &lent, 1) != 0 || actors.count != 9 || lent.slot != 9) return 55;
    return 0;
}
