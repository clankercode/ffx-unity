#ifndef FFX_UNITY_CORE_H
#define FFX_UNITY_CORE_H

/* Included by ffx_unity.h. */
typedef struct ffxu_vec2i { int32_t x, y; } ffxu_vec2i;
typedef struct ffxu_rect { double x, y, width, height; } ffxu_rect;
typedef struct ffxu_pad {
    uint32_t packet_number;
    uint16_t buttons;
    uint8_t left_trigger, right_trigger;
    int16_t thumb_lx, thumb_ly, thumb_rx, thumb_ry;
} ffxu_pad;
enum { FFXU_MOUSE_MOTION = 0, FFXU_MOUSE_BUTTON = 1, FFXU_MOUSE_WHEEL = 2 };
enum { FFXU_MOUSE_LEFT = 1, FFXU_MOUSE_RIGHT = 2, FFXU_MOUSE_MIDDLE = 3,
       FFXU_MOUSE_X1 = 4, FFXU_MOUSE_X2 = 5 };
/* For a wheel event dy is in 120 units/notch; positive scrolls up. */
typedef struct ffxu_mouse {
    int32_t kind, button, dx, dy, x, y, pressed;
} ffxu_mouse;

uint32_t ffxu_abi_version(void);
/* JSON: ffx_rust_commit, state_api_version, library_version. */
int32_t ffxu_version(char *buf, uint32_t cap);
/* Registers the host platform for the process; a second start is not
 * supported, even after stop. Returns NULL with error text on immediate
 * failure. Pass the game directory and a separate absolute save directory. A new
 * or empty save directory is marked as a sandbox on first use. */
ffxu_game *ffxu_start(const char *game_dir, const char *documents, char *error, uint32_t cap);
/* Waits at most 2 seconds (or a shorter timeout in seconds). Returns 1 if
 * stopped, -1 if detached on timeout, 0 for NULL. Always consumes non-NULL g.
 * Do not unload the library before process exit if a thread was detached. */
int32_t ffxu_stop(ffxu_game *g, double timeout);
int32_t ffxu_is_running(ffxu_game *g);
int32_t ffxu_last_error(ffxu_game *g, char *buf, uint32_t cap);

/* JSON: running, booted, error, outcome, seconds, focused, audio_running, audio_queued, audio_underruns,
 * audio_mean_queued, audio_pulled, audio_dropped, audio_queued_ms, audio_mean_queued_ms,
 * audio_output_latency_ms, audio_latency_ms, updates, flips, game_time, map,
 * previous_map, entrance, story, event_frame, stopped, keys, message_boxes. */
int32_t ffxu_state(ffxu_game *g, char *buf, uint32_t cap);
/* The host's timing since the last call, as text ("updates N update_ms A max M flips ... main_busy_ms ..."); each
 * call starts a new window. Empty before the game boots. A diagnostic. */
int32_t ffxu_timing(ffxu_game *g, char *buf, uint32_t cap);
/* Both forms return the same held state API packet pair; absent packets have
 * NULL ptr and zero len. Metadata JSON: update, previous_update (alias prev_update), age and
 * interval (seconds), timestamp_usec (since start, zero when absent).
 * On a sizing probe copy only after a call with sufficient cap. */
int32_t ffxu_snapshots(ffxu_game *g, ffxu_buf *prev, ffxu_buf *curr, char *buf, uint32_t cap);
int32_t ffxu_snapshots_held(ffxu_game *g, ffxu_buf *prev, ffxu_buf *curr, char *buf, uint32_t cap);
int64_t ffxu_snapshot_update(ffxu_game *g);
/* The game's ticks (`Sg_MainLoop` calls, 30 a second at 1×) so far, or -1 without a game. The FPS
 * HUD's ticks/s card samples this every display frame; a cheap counter read, no state parse. */
int64_t ffxu_snapshot_tick(ffxu_game *g);

/* ABI 3 FXDR: bit 0 of the little-endian word at offset 6 means glow
 * follows Main VFX (always before DTT). This bit describes the returned
 * capture, including when a fallback frame is returned. */
int32_t ffxu_effect_draws(ffxu_game *g, int64_t update, ffxu_buf *out);
int32_t ffxu_effect_draws_held(ffxu_game *g, int64_t update, ffxu_buf *out);
/* Additive ABI 3 export; FXDR is unchanged. One topology byte per returned
 * draw (1 indexed lines, 0 legacy triangles), including on fallback. Copy
 * both held buffers before the next effect-draw export or game close. */
int32_t ffxu_effect_draws_with_topology_held(ffxu_game *g, int64_t update, ffxu_buf *out, ffxu_buf *topology);
int32_t ffxu_effect_draws_address(ffxu_game *g, ffxu_buf *out);
/* Little-endian int32 stream from gd-ffx's effect-owner encoder. */
int32_t ffxu_effect_draw_owners(ffxu_game *g, int64_t update, ffxu_buf *out);
int32_t ffxu_cloth_held(ffxu_game *g, int64_t update, ffxu_buf *out);
int32_t ffxu_cloth_address(ffxu_game *g, ffxu_buf *out);

int32_t ffxu_request_battle(ffxu_game *g, int64_t field, int64_t group, int64_t formation);
/* Queues eight party slots (0xff for empty) on the game thread before a
 * subsequently queued battle. Completion appears in ffxu_request_results.
 * Refused (0) while the save block is borrowed (lane B601): it is part of it. */
int32_t ffxu_set_battle_party(ffxu_game *g, const uint8_t *party, uint32_t len);
/* Self-checks only (lane B21): fills party actor `actor`'s Overdrive gauge
 * to its full mark at the battle's first turn menu, as ffx-rust's
 * battle-overdrive replay does. Refused (0) unless the process runs a
 * --selftest-* check. The result appears in ffxu_request_results. */
int32_t ffxu_selfcheck_full_gauge(ffxu_game *g, uint32_t actor);
/* Self-checks only: unlocks all four of Wakka's Slots commands (0x3074..=0x3077:
 * Element, Attack, Status, Aurochs Reels) in g_SaveData's shared command flags.
 * Refused (0) unless the process runs --selftest-overdrive. The result appears
 * in ffxu_request_results. */
int32_t ffxu_selfcheck_unlock_wakka_reels(ffxu_game *g);
/* Lane B383 (self-checks only): sets SAVE_MENU bit 0x800 (Aeons: Normal) so
 * developer saves play full summon intros. Refused (0) unless both --bench and
 * --bench-full-summons are active. The result appears in ffxu_request_results. */
int32_t ffxu_selfcheck_full_summons(ffxu_game *g);
/* Development only (lane B310): call right before ffxu_start in dev builds so
 * that game accepts ffxu_request_battle_win. ffxu_start takes the permission
 * (one-shot); without it every ffxu_request_battle_win is refused (0). */
void ffxu_enable_dev_battle_win(void);
/* Developer shortcut (lane B92, gated by lane B310): ends the active battle as
 * a victory through the game's own end-of-battle path
 * (Native_7034_BtlSetEndForced(2)). Refused (0) unless ffxu_enable_dev_battle_win
 * was called before ffxu_start. Result appears in ffxu_request_results. */
int32_t ffxu_request_battle_win(ffxu_game *g);
/* Lane B565: ends the active battle as the party falling (END_FORCED 1), through
 * the game's own end path. Refused (0) unless ffxu_enable_dev_battle_win was
 * called before ffxu_start and the process was started with --selftest-wipe.
 * Result appears in ffxu_request_results. True means queued, not that it ended. */
int32_t ffxu_request_battle_lose(ffxu_game *g);
/* Lane B530 (lua-eval, dev builds): call right before ffxu_start so the game
 * accepts ffxu_eval_read / ffxu_eval_write / ffxu_eval_base. ffxu_start takes
 * the permission (one-shot, as battle-win); without it every eval memory call
 * is refused (-1 / 0 / 0), so release builds cannot probe game memory. */
void ffxu_enable_dev_eval(void);
/* Lane B530: the guest image base eval addresses rebase from (0 without dev
 * eval). Addresses at or above it are the game's; below it is refused. */
uint32_t ffxu_eval_base(ffxu_game *g);
/* Lane B530: copies up to 4096 bytes at addr into buf (cap bytes). Returns the
 * count copied, -1 on a refusal (ffxu_last_error says which): a range that is
 * not mapped is refused whole, never answered with zeros. */
int32_t ffxu_eval_read(ffxu_game *g, uint32_t addr, uint8_t *buf, uint32_t cap);
/* Lane B530: queues 1..4096 bytes at addr on the game thread at its frame
 * boundary. 1 when queued, 0 when refused now. The outcome (an unmapped range
 * refused included) comes from ffxu_eval_write_result, never ffxu_request_results. */
int32_t ffxu_eval_write(ffxu_game *g, uint32_t addr, const uint8_t *data, uint32_t len);
/* Lane B530: the outcome of the queued write once the game thread reached its
 * frame boundary: "eval write: N bytes @0x... old=... new=..." or "eval write
 * refused: ...". Empty until then. (Text convention: buf/cap, the length back; the
 * outcome is handed over only when cap holds it whole, so a caller that got only
 * the length and asks again still finds it.) */
int32_t ffxu_eval_write_result(ffxu_game *g, char *buf, uint32_t cap);
/* Lane B148 (load anywhere): ends the active battle as an escape through the
 * game's own end-of-battle path (END_FORCED 3), so that a load can follow in
 * the field. Result appears in ffxu_request_results ("battle leave: ..."). */
int32_t ffxu_request_battle_leave(ffxu_game *g);
/* Lane B434: a load's way out of a battle that stays busy past the frontend's
 * bound (a command that never ends): ends it at the next frame boundary
 * through the game's soft-reset end path with END_KIND 5 (MsBattleFree, then
 * back to the field), when the game's soft-reset gates allow it. Result
 * appears in ffxu_request_results ("battle force end: ..."). */
int32_t ffxu_request_battle_force_end(ffxu_game *g);
int32_t ffxu_request_devsave(ffxu_game *g, int64_t n);
/* Opt into front-end ownership before entering a stock save/load screen. */
int32_t ffxu_set_owned_save_screen(ffxu_game *g, int32_t on);
/* 0 closed, 1 game-requested load, 2 game-requested save. */
int32_t ffxu_save_screen(ffxu_game *g);
/* Queue the stock close sequence for the owned screen. */
int32_t ffxu_close_save_screen(ffxu_game *g);
/* Cached at a game boundary: 0 unknown, 1 free control in the field (save and
 * load), 2 blocked, 3 battle, 4 the title with its menu idle (load only). */
int32_t ffxu_save_availability(ffxu_game *g);
/* Whether a save can be loaded now (lane B148): 0 unknown, 1 yes (free field
 * control, the title's idle menu or its own Load screen), 7 yes, leaving what
 * runs (a cutscene, dialogue, a movie, a menu), 3 battle (leave it first with
 * ffxu_request_battle_leave), 5 a map change is queued, 6 the title is not
 * ready yet, 8 the game's save screen is open or saving, 9 name entry is open,
 * 10 a blitzball match is running, 11 a battle's game over is running, 2 no
 * event runs yet. */
int32_t ffxu_load_availability(ffxu_game *g);
/* Request one pack on the game thread; free field control is rechecked there. */
int32_t ffxu_request_save_pack(ffxu_game *g);
/* 0 not ready, 1 packed (capacity >= 0x6900, metadata is UTF-8 JSON),
 * -1 game rejection (metadata is UTF-8 error), -2 undersized (retains result). */
int32_t ffxu_take_save_pack(ffxu_game *g, uint8_t *bytes, uint32_t capacity,
                            char *metadata, uint32_t metadata_capacity);
/* Active book: 0 Classic, 1 Anywhere. A load copies bytes before returning. */
int32_t ffxu_save_book(ffxu_game *g);
/* Pre-flight validation (size, playable map, CRC, book folder) before leaving
 * a battle for a load. Returns 1 if loadable, 0 with reason in ffxu_last_error. */
int32_t ffxu_validate_save_load(ffxu_game *g, const uint8_t *bytes, uint32_t len, int32_t book);
int32_t ffxu_request_load_pack(ffxu_game *g, const uint8_t *bytes, uint32_t len, int32_t book);
/* 0 not ready, 1 queued scene jump, -1 rejected, -2 undersized (retains result). */
int32_t ffxu_take_save_load(ffxu_game *g, char *message, uint32_t capacity);
/* The game's own save writes since the last call, as a UTF-8 JSON array of
 * {"book": 0 Classic | 1 Anywhere, "slot", "kind", "playSeconds"}. Kinds:
 * "saved"; "kept": the write left the slot empty or short and the slot's
 * last good copy (<slot>.bak, kept before every write) was put back;
 * "failed": the same with no copy to put back. Returns 0 when there is
 * nothing, the text's length, or -2 when the buffer is too small (kept). */
int32_t ffxu_take_save_guard(ffxu_game *g, char *text, uint32_t capacity);
/* Lane B601 (mp-save-borrow, docs/multiplayer-save-borrow.md): whose save the
 * live block is: 0 the player's own, 1 borrowed for a shared battle (every
 * save writer, the game's and FFXU's, is refused). g may be NULL (after a stop). */
int32_t ffxu_save_borrow_state(ffxu_game *g);
/* What the borrow did since the last call, as a UTF-8 JSON array of objects
 * with a "kind": "refused" ("writer", "text" for the player), once per writer
 * and shared battle; "borrowed"; "not_borrowed" ("text": why the borrow asked
 * for did not happen); "restored" ("exit": win, flee, lost, reset,
 * ended, game over, title, load, devsave, abort, restore, no battle;
 * "differs": bytes unlike the player's own before the spoils, "room_changed",
 * "spoils" paid {"gil", "items" [[id, n]], "ap" [[character, n]]}, "errors").
 * 0 nothing, the text's length, -2 too small (kept). */
int32_t ffxu_take_save_borrow_events(ffxu_game *g, char *text, uint32_t capacity);
/* Borrows the live save block at the next boundary: the player's own is kept
 * natively, block (len exactly 0x68c0) is written over it, and every save
 * writer is refused until the player's own is back, which the native side does
 * by itself at every end of the battle. keep: 1 the player's config word (not
 * its sphere grid kind, bits 14-15), 2 the player's names. 1 queued, 0 refused
 * (ffxu_last_error); then "save borrow: ..." or "err save borrow ..." in
 * ffxu_request_results. Requests of other kinds do not queue behind it: one
 * for a battle or a battle party, made right after, can be served first. Wait
 * for ffxu_save_borrow_state == 1 before making it. */
int32_t ffxu_request_save_borrow(ffxu_game *g, const uint8_t *block, uint32_t len, uint32_t keep);
/* The characters this player commands (bit 0 Tidus .. 6 Rikku); calls add up.
 * None: no spoils. Runs after the requests made before it, so it may follow
 * ffxu_request_save_borrow at once. 1 queued, 0 no game; then "save commanded:
 * ..." or "err save commanded refused: ..." in ffxu_request_results. */
int32_t ffxu_save_borrow_commanded(ffxu_game *g, uint32_t characters);
/* The player's own block back without spoils: at the next boundary, or once a
 * running battle is over and every game menu is closed (the guard stays on
 * until then). After the battle's end it changes nothing: the block goes back
 * by itself, with what was won. 1 queued, 0 no game. */
int32_t ffxu_request_save_abort(ffxu_game *g);
/* The same, paying these spoils instead of the measured ones: count items of
 * two words (id, amount 1..99), ap seven words (NULL: none). 1 queued, 0 refused. */
int32_t ffxu_request_save_restore(ffxu_game *g, uint32_t gil, const uint32_t *items, uint32_t count,
                                  const uint32_t *ap);
/* Self-checks only. Action 1: from free control in the field, back to the
 * title the way a game over goes; the result is in ffxu_request_results.
 * Action 2: the next save the game writes stops the game between its open
 * (the file is emptied) and its write. Action 3: the next save the game
 * writes fails as an open that emptied the file and gave no FILE does (the
 * game goes on; the event's kind is "kept" or "failed"). Action 4 (lane B601):
 * calls each of the game's own save writers once. Action 5 (lane B601): save
 * writers are refused, as in a shared battle, until the game stops. */
int32_t ffxu_saves_test_hook(ffxu_game *g, int32_t action);
/* Queues AtelSetEventJump2(map, entrance, 0) on the game thread at the next
 * frame boundary after validating the target room/entrance and live field
 * state (lane B66). Returns 1 when queued; 0 with last_error set when refused. */
int32_t ffxu_request_map_jump(ffxu_game *g, int32_t map, int32_t entrance);
/* Cheap pre-check for ffxu_request_map_jump (lane B66): returns 0 (empty text)
 * when a jump to (map, entrance) is allowed now, the UTF-8 byte length of the
 * refusal reason when refused, or -1 on error. */
int32_t ffxu_map_jump_check(ffxu_game *g, int32_t map, int32_t entrance, char *buf, uint32_t cap);
/* Lane B137: static native refusal table for room ids 0..401 as JSON {"3":"...",...}. */
int32_t ffxu_map_jump_refused_rooms(char *buf, uint32_t cap);
/* Lane B137: live g_SaveData fields for the room graph (visited/current/story/airship) as JSON. */
int32_t ffxu_room_graph_save_state(ffxu_game *g, char *buf, uint32_t cap);
/* Drains asynchronously completed requests; JSON array of strings. A sizing
 * probe/undersized buffer does not consume results. A request that was refused
 * or failed answers with a line that starts with "err ". Lines starting "devboot:"
 * are notes about a developer save's sphere-grid rebuild (devboot.rs), not
 * answers to a request; readers picking a request's answer skip them. */
int32_t ffxu_request_results(ffxu_game *g, char *buf, uint32_t cap);
double ffxu_set_speed(ffxu_game *g, double speed);
double ffxu_speed(ffxu_game *g);
/* The speed the game runs at now: ffxu_speed, or a full-screen movie's cap below it. */
double ffxu_speed_running(ffxu_game *g);
/* Process-wide menu directional hold-repeat speed preset (0 Normal, 1 Fast [default], 2 Fastest; lane B359). */
int32_t ffxu_set_menu_repeat_speed(int32_t preset);
/* ffxu_minigame_state (lane B163): whether one of the game's timed mini-games runs in the newest update,
 * from the game's own markers (native/ffx-unity-core/src/minigame.rs), so the frontend can run it at x1.
 * Low byte: 0 none, 1 a field worker polls the raw pad in a loop (the Jecht Shot), 2 an Overdrive window is open, 3 a map where the game's speed booster stays off (blitzball,
 * the chase of Sin, Home's escape), 4 battle magic where the booster stays off, 5 a field worker runs a game
 * clock (lane B170: chocobo races, butterflies, cactuars), 6 a blitzball match's event (any match map), 7 a
 * field worker in a challenge loop that reads the player and starts a battle on a fail (lane B177: Gagazet's
 * ring throw, the icicles inside Sin), 8 a guard that fights on touch walking its route (the Macalania Temple
 * escape), 9 a conveyor ride whose director arms held-pad junctions (the Bevelle Cloister's moving floor),
 * 10 the Thunder Plains' lightning dodge (lane B248: a raw-pad loop of the ka/kami0000 or ka/kami0300 event; the
 * frontend keeps the player's speed there unless Settings > Game says otherwise).
 * For 1, 5, 7, 8, 9 and 10, bits 8..15 hold the controller and bits 16..31 the worker. 0 without a game. */
uint32_t ffxu_minigame_state(ffxu_game *g);
/* ffxu_pause_fade (lane B418): the game's own pause transition in the newest update, for the frontend's pause
 * card and glass: its depth, 0 (none) to 64 (in full), 0x80 - g_PauseFade while g_PauseOn. Start steps it by 4
 * an update each way, 16 updates in and 16 out (g_PauseOn stays set until the fade is back out). 0 without a game. */
uint32_t ffxu_pause_fade(ffxu_game *g);
/* ffxu_request_title (lane B418): "Quit to Start Screen": the game's own way back to the title (AtelJumpGameOver,
 * as after a lost battle) at the next boundary, only where a load may go (load availability 1 or 7, not at the
 * title). 1 queued, 0 refused or no game; the result is in ffxu_request_results. The frontend leaves a battle and
 * closes a movie or menu first. */
int32_t ffxu_request_title(ffxu_game *g);
/* ffxu_take_title_result (lane B418): the last ffxu_request_title's outcome once its boundary job ran: 1 jumped,
 * -1 refused (reason in ffxu_request_results), 0 not yet or nothing asked. A non-zero answer is read once. */
int32_t ffxu_take_title_result(ffxu_game *g);

/* ffxu_lightning_record (lane B248): the Thunder Plains' lightning dodge counters, as the game's own event scripts
 * keep them (native/ffx-unity-core/src/lightning.rs: each event's own variables, found as AtelGetRealVarAdrs
 * finds them). Returns 1 and fills *out where a plains or Agency event runs and its variables were read, else 0. */
typedef struct ffxu_lightning {
    uint32_t known;  /* 1 */
    int32_t strikes; /* every bolt so far */
    int32_t dodged;  /* every bolt dodged */
    int32_t best;    /* the longest run of dodged bolts */
    int32_t streak;  /* the run in progress */
} ffxu_lightning;
uint32_t ffxu_lightning_record(ffxu_game *g, ffxu_lightning *out);
/* ffxu_magic_urn_record (lane B516): the Magic Urn battles' shared pick and outcome, as the game's own battle
 * scripts read them (native/ffx-unity-core/src/magic_urn.rs: monster ctrl work 3's storage 1, pick at +0x24,
 * outcome at +0x28). The pick (0..4) marks the guaranteed-Wrong! urn at slot 20 + pick; slot 20 is m202 (the real
 * urn) and slots 21..24 are m255 copies. Returns 1 and fills *out in the urn formations nagi05_06 (0x01AE0006) and
 * nagi05_50 (0x01AE0032) while its storage was read, else 0. Read-only. */
typedef struct ffxu_magic_urn {
    uint32_t known;  /* 1 */
    uint32_t scene;  /* MsGetBattleScene (field << 16 | formation) */
    int32_t pick;    /* 0..4: the trap index; trap slot = 20 + pick */
    int32_t outcome; /* 100 at rest, 0..7 Bingo! prize, 8 Wrong! */
    uint32_t hit_mask; /* bits 0..4: urn slot 20+k already hit (a second hit is always Wrong!) */
} ffxu_magic_urn;
uint32_t ffxu_magic_urn_record(ffxu_game *g, ffxu_magic_urn *out);
/* ffxu_ronso_record (lane B270): Kimahri's party/battle status, learnt Ronso Rages (from
 * STATUS_ROM + MsGetSaveCommand(3, id), the same source Triangle > Overdrive reads) and each active
 * enemy's Lancet command (actor[20 + k] + 0xf88 -> +6, u16; 0 when absent or teaches none).
 * Read-only. Returns 1 and fills out/rages/enemy_rages when kernel/save tables are loaded, else 0. */
typedef struct ffxu_ronso {
    uint32_t valid;      /* 1 */
    uint32_t joined;     /* 1 when Kimahri is a party member (active or reserve) */
    uint32_t in_battle;  /* 1 when Kimahri is active on the battlefield now */
    uint32_t rage_count; /* number of learnt command IDs written into rages */
} ffxu_ronso;
uint32_t ffxu_ronso_record(ffxu_game *g, ffxu_ronso *out,
                           uint16_t *rages, uint32_t rages_cap,
                           uint16_t *enemy_rages, uint32_t enemies_cap);
/* ffxu_capture_record (lane B291, shared with B289 arena-ui): the monster arena's list as the game counts it
 * (AtelCheckCaptMonster's 139 rows at 0x00c86708: areas[i] = row +4, the Area Conquest area 2..14 or 100..102;
 * species[i] = row +2), captures[i] (MsGetMonsterCapture(i), 0..10), the first three party members (battle party
 * in battle, front line outside it; 0xff empty) and whether each one's equipped weapon has Capture (0x807a), and
 * enemy_arena[k] (actor 20 + k + 0x6d6, the arena fiend; 0xffff when absent, inactive or none). party and
 * party_capture hold 3 entries. Read-only; any array may be NULL. Returns 1 when the arena list was read, else 0. */
typedef struct ffxu_capture {
    uint32_t valid;         /* 1 */
    uint32_t in_battle;     /* 1 in battle: party is the battle party */
    uint32_t capture_ready; /* 1 when one of the first three has a Capture weapon */
    uint32_t rows;          /* rows written into captures/areas/species */
} ffxu_capture;
uint32_t ffxu_capture_record(ffxu_game *g, ffxu_capture *out,
                             uint8_t *party, uint8_t *party_capture,
                             uint8_t *captures, uint8_t *areas, uint16_t *species, uint32_t rows_cap,
                             uint16_t *enemy_arena, uint32_t enemies_cap);
/* Lane B291, self-checks only (--selftest-capture-helper; refused otherwise): Capture on the equipped weapons of the
 * len (1..8) characters in chrs (save indices), queued for the next update. Returns 1 when queued. */
int32_t ffxu_selfcheck_give_capture(ffxu_game *g, const uint8_t *chrs, uint32_t len);
/* Seconds of the game's mix between the mixer and what is heard (the native
 * queue and the time-stretch, not Unity's buffer), and in rate (if not NULL)
 * the mix's stretch rate now: a stock movie's picture clock. */
double ffxu_audio_heard_behind(double *rate);
/* The manager movie's sound as heard, in movie seconds (-1: no sound track,
 * -2: not playing yet), from where its reads fell in the game's mix; in rate
 * (if not NULL) the mix's stretch rate now: a stock movie's picture clock. */
double ffxu_movie_heard(double *rate);
/* The player's pause (the Esc menu) holds the game's sound in place (1) or
 * lets it go on (0): voices, music and a movie's stream resume from where
 * they stopped. Returns 1 when there was an output to hold. */
int ffxu_audio_set_paused(int on);
/* Per-bus pause bitmask (bit b holds bus b: 0 music, 1 ambience, 2 voice, 3 effects, 4 movie). Returns 1 when ready. */
int ffxu_audio_set_paused_buses(uint32_t mask);
/* Allows the game mix's time-stretch at speeds other than 1x (the default),
 * or turns it off (the mix as it is at every speed). Process-wide. */
int32_t ffxu_audio_set_stretch(int32_t on);
/* The game's mix one bus at a time (1, the default: music and ambience can play
 * in real time while the rest follows the game's speed) or summed and stretched
 * as a whole (0). Process-wide; returns the setting. */
int32_t ffxu_audio_set_buses(int32_t on);
/* Plays bus 0 (music) or 1 (ambience) in real time (1, the default) or at the
 * game's speed (0). Returns the setting, or -1 for another bus (voices, effects
 * and a movie always follow the game). Applies at the next block. */
int32_t ffxu_audio_set_realtime(int32_t bus, int32_t on);
/* Test capture: seconds of each bus's input and the summed output, raw
 * interleaved stereo float at 48 kHz, into the folder dir (music.f32,
 * ambience.f32, voice.f32, effects.f32, movie.f32, out.f32). 1: started. */
int32_t ffxu_audio_bus_dump(const char *dir, double seconds);
/* Requests an update-boundary park or resumes it; game wall time still runs,
 * but the parked time is kept out of the frame pacing (no catch-up after).
 * Returns 1 if accepted. Poll is_paused for the boundary acknowledgement. */
int32_t ffxu_set_paused(ffxu_game *g, int32_t on);
/* 1 only when parked; may be 0 while a step or a boundary job runs. */
int32_t ffxu_is_paused(ffxu_game *g);
/* Queues a positive number of updates while pause is requested. */
int32_t ffxu_step(ffxu_game *g, uint32_t updates);
/* Removes native frame pacing and mutes audio; snapshots still publish.
 * The frontend chooses whether to present them. Returns 0 if not booted. */
int32_t ffxu_set_fast(ffxu_game *g, int32_t on);

void ffxu_scan_input(ffxu_game *g, int64_t scan, int32_t down);
void ffxu_mouse_input(ffxu_game *g, const ffxu_mouse *event);
void ffxu_mouse_exited(ffxu_game *g);
void ffxu_set_window(ffxu_game *g, const ffxu_vec2i *size, const ffxu_vec2i *screen,
                     const ffxu_vec2i *origin);
void ffxu_set_focus(ffxu_game *g, int32_t focused);
/* Lane B69: the window is minimized (1) or shown (0). From the next frame
 * boundary, hidden frames skip the game's draw work for the null device; the
 * game, its clock and its sound run on. Returns 1 when accepted. */
int32_t ffxu_set_hidden(ffxu_game *g, int32_t on);
/* Lane B69: the hidden flag's state as JSON (asked, frame, frames, fills,
 * meshes, shadows). Returns the length, as the other text calls. */
int32_t ffxu_hidden_state(ffxu_game *g, char *buf, uint32_t cap);
void ffxu_set_poll_pads(ffxu_game *g, int32_t on);
/* Increment (wrapping is allowed) when any pad input changes. The game
 * decodes a pad only when packet_number differs from its last poll. */
void ffxu_pad_state(ffxu_game *g, int32_t index, const ffxu_pad *state);
void ffxu_pad_removed(ffxu_game *g, int32_t index);
typedef struct ffxu_vibration { uint16_t low_frequency, high_frequency; } ffxu_vibration;
/* Returns 1 for a connected pad; otherwise returns 0 and zeroes out. */
int32_t ffxu_pad_vibration(ffxu_game *g, int32_t index, ffxu_vibration *out);
/* Writes frames of interleaved 48-kHz stereo, returning the queued frames
 * copied. The remainder is zeroed. Safe on Unity's audio thread. Resample
 * and remap channels in Unity if its output format differs. */
int32_t ffxu_audio_pull(ffxu_game *g, float *dst, int32_t frames);
/* Lane B255: prints the per-hook fire counts collected when --hook-census or
 * FFXU_HOOK_CENSUS=1 is active (returns number of hooked addresses, 0 when off, -1 on an error). */
int32_t ffxu_hook_census_dump(void);

/* Lane B603 (mp-battle-tap): the battle tap, off by default (docs/multiplayer-battle-tap.md). It observes
 * the battles this game plays at the points the desktop multiplayer mod does, and never changes them.
 *
 * ffxu_battle_sync_arm: on != 0 taps every battle that starts from now on (one already running is not
 * tapped, nor is one the tap was armed or disarmed in the start of); rules is the protocol's Start rules
 * byte (0: no parity rule, the hash with the cue count). Turns are always counted as under ParityV1 (0x01), whatever
 * the rules: only cues the game accepted. Without ParityV1 the desktop mod counts every call, so after a refused cue
 * (a full input queue, rare) its later turn numbers are one higher than these.
 * Returns 1, or 0 without a game or for rules the tap cannot hash truthfully (0x20 Pvp, 0x02 ParityV2 without
 * 0x01 ParityV1; lane B612: a battle not held at the load barrier starts without ParityV2, as its start says),
 * leaving the tap as it was. on == 0 disarms it (always 1); what was captured stays readable. */
int32_t ffxu_battle_sync_arm(ffxu_game *g, int32_t on, uint32_t rules);
#define FFXU_BATTLE_SYNC_BLOCK 0x68C0u
/* A battle's start: the seed and the save block as they were before the game's MsBattleExe drew from or
 * wrote either; the label and the first strike as it left them. */
typedef struct ffxu_battle_start {
    uint32_t battle;        /* the tapped battle's number in this process, from 1 */
    uint32_t update;        /* the game update it started in */
    uint32_t scene;         /* the label: map << 16 | formation (MsBattleGetNum) */
    int32_t first_strike;   /* -1 none forced, 1 the party, 2 the monsters */
    uint32_t encounter_a;   /* the encounter type's two bytes (MsBattleLabelExe's a and b) */
    uint32_t encounter_b;
    uint32_t rules;         /* the rules byte the battle is hashed under */
    uint32_t seed_digest;   /* FNV-1a 32 of the seed's 282 bytes: brnd, rnd, rnd2, rand_fixed (u16) */
    uint32_t block_digest;  /* FNV-1a 32 of the save block */
    uint32_t block_len;     /* FFXU_BATTLE_SYNC_BLOCK */
    uint32_t brnd[68];
    uint32_t rnd, rnd2;
    uint32_t rand_fixed;    /* 16 bits */
} ffxu_battle_start;
/* The newest tapped battle's start, and its save block when block is not null (block_cap at least
 * FFXU_BATTLE_SYNC_BLOCK), both of the same battle. Returns 1, 0 before the first tapped battle or without
 * a game, -1 for a bad buffer. The block is a player's save: never log it. */
int32_t ffxu_battle_sync_start(ffxu_game *g, ffxu_battle_start *out, uint8_t *block, uint32_t block_cap);
/* Where the tap stands. A turn is a command cue the game accepted (MsRegistInputCue); its hash is taken
 * right after, as the desktop multiplayer mod does (docs/multiplayer-battle-tap.md). */
typedef struct ffxu_battle_sync_state {
    uint32_t armed;    /* 1 while armed */
    uint32_t running;  /* 1 while a tapped battle runs */
    uint32_t battle;   /* the newest tapped battle's number, 0 before the first */
    uint32_t turn;     /* its newest accepted turn, from 1; 0 before it */
    uint32_t actor;    /* that turn's actor slot */
    uint32_t hash;     /* the state hash after it was accepted */
    uint32_t update;   /* the game update it was accepted in */
} ffxu_battle_sync_state;
/* Returns 1, or 0 without a game or for a null out. */
int32_t ffxu_battle_sync_status(ffxu_game *g, ffxu_battle_sync_state *out);
/* What the tap saw, one event each. The newest 1024 are kept. a, b and c by kind:
 *   START  a the scene (label), b the first strike (int32_t), c the seed digest; turn 0
 *   TURN   a the actor's slot, b the state hash; turn is its number, from 1
 *   MENU   a the actor whose command window opened; turn is the newest accepted turn
 *   END    a the result, b the game's own end kind (1 fell, 2 and 4 won, 3 and 5 fled, 6 soft reset, 0
 *          none), c 1 at a game over, point the save hash (below), 0 for none
 * A battle's end always follows its start. ABORTED is a battle thrown away: left for a load
 * (ffxu_request_battle_leave, b 3, or ffxu_request_battle_force_end, b 5: a real flee has the same b but
 * is ESCAPE), the soft reset (b 6), or freed without the game's end (b 0). UNKNOWN is one the tap was
 * disarmed in. The end comes when the field takes over: a game over's only once the player dismissed its
 * screen.
 * The save hash is the desktop multiplayer mod's of its End message: FNV-1a 32 of the live save block's bytes
 * [0, 0xbc) and [0xc0, 0x3d0c), all but the play time, before the results pay anything out. A game over, an
 * ABORTED and an UNKNOWN have none. */
#define FFXU_BATTLE_EVENT_START 1u
#define FFXU_BATTLE_EVENT_TURN 2u
#define FFXU_BATTLE_EVENT_MENU 3u
#define FFXU_BATTLE_EVENT_END 4u
#define FFXU_BATTLE_RESULT_UNKNOWN 0u
#define FFXU_BATTLE_RESULT_VICTORY 1u
#define FFXU_BATTLE_RESULT_ESCAPE 2u
#define FFXU_BATTLE_RESULT_DEFEAT 3u
#define FFXU_BATTLE_RESULT_ABORTED 4u
typedef struct ffxu_battle_event {
    uint64_t seq;       /* from 1, never reused in this process */
    uint32_t kind;
    uint32_t battle;    /* the tapped battle's number */
    uint32_t update;    /* the game update */
    uint32_t turn;
    uint32_t a, b, c;
    uint32_t point;     /* POINT, COMMAND, UNFIT: the menu point's number; END: the save hash; else 0 */
} ffxu_battle_event;
/* Copies up to max events with seq > after into out, oldest first, and into *lost (may be null) how many
 * after `after` are gone already. Returns the events copied, 0 without a game, -1 for a null out. Poll
 * with the last seq seen; no allocation. */
int32_t ffxu_battle_sync_events(ffxu_game *g, uint64_t after, ffxu_battle_event *out, uint32_t max,
                                uint64_t *lost);

/* Lane B606 (mp-battle-drive): starting and playing a battle another game started. Needs the tap armed;
 * nothing here acts otherwise. docs/multiplayer-battle-tap.md, "Drive".
 *
 * ffxu_battle_sync_drive_start: starts the battle start describes (scene, first_strike, encounter_a and _b,
 * rules, brnd, rnd, rnd2, rand_fixed; its other fields are ignored) at the next frame boundary. block
 * (block_len exactly FFXU_BATTLE_SYNC_BLOCK) is written over the live save block first, but for what keep
 * names; null plays on the live one. The player's own block is not kept here, so none starts without a borrow
 * (ffxu_request_save_borrow) that is held and has had no battle yet: else REFUSED says NOT_BORROWED, with nothing
 * written. The borrow counts from its frame boundary on, so wait for ffxu_save_borrow_state == 1.
 * Returns 0 when accepted, else FFXU_BATTLE_REFUSED_*. An accepted start can still fail: then a REFUSED event
 * says why (a), and the live block is as it was unless the game had already been asked (GAME after a START
 * request, REPLACED). */
#define FFXU_BATTLE_KEEP_CONFIG 1u /* the live config word, but not its sphere grid kind (bits 14-15) */
#define FFXU_BATTLE_KEEP_NAMES 2u  /* the names the player gave */
#define FFXU_BATTLE_REFUSED_NO_GAME 1
#define FFXU_BATTLE_REFUSED_DISARMED 2
#define FFXU_BATTLE_REFUSED_BAD_START 3 /* a size or a value the game cannot take */
#define FFXU_BATTLE_REFUSED_RULES 4     /* rules other than ParityV1 0x01, ParityV2 0x02 with it, NoGameOver 0x40, HashNoCues 0x80 */
#define FFXU_BATTLE_REFUSED_IN_BATTLE 5 /* a battle runs or is asked for */
#define FFXU_BATTLE_REFUSED_LOCKED 6    /* the game takes no battle now */
#define FFXU_BATTLE_REFUSED_BUSY 7      /* no field, a room change, a menu, a movie: later */
#define FFXU_BATTLE_REFUSED_PENDING 8   /* another driven start waits */
#define FFXU_BATTLE_REFUSED_GAME 9      /* the game did not take it */
#define FFXU_BATTLE_REFUSED_REPLACED 10 /* the game cancelled it, or started another battle instead */
#define FFXU_BATTLE_REFUSED_NOT_BORROWED 11 /* the player's own save block is not kept */
#define FFXU_BATTLE_REFUSED_NO_CONTROL 12 /* _begin only: a talk, a cutscene or an event's effect */
#define FFXU_BATTLE_EVENT_REFUSED 5u    /* a driven start that became no battle: a is why */
int32_t ffxu_battle_sync_drive_start(ffxu_game *g, const ffxu_battle_start *start, const uint8_t *block,
                                     uint32_t block_len, uint32_t keep);

/* Lane mp-duel-six-actor-spike: a duel, three of the party against three, as the desktop multiplayer mod plays it
 * (docs/multiplayer-duel-engine.md). ffxu_battle_sync_drive_duel is _drive_start for one, on both duelists' games: the
 * barrier, seats, commands and events are a driven battle's. The START needs the rules 0x20 and ParityV1 0x01 (else
 * REFUSED_RULES: without the seed put back at the barrier the two games part at the first turn), the label
 * FFXU_DUEL_STAGE, first_strike -1 and both encounter bytes 0; it may have ParityV2 0x02, NoGameOver 0x40 and
 * HashNoCues 0x80. The block, which must be given, has team A's three in front (0xff past them) and team B's first in
 * the reserve, team B's records and gear merged in already. keep is 0 or FFXU_BATTLE_KEEP_CONFIG; _KEEP_NAMES is a
 * REFUSED_BAD_START, for the block has the names of both teams. A TURN event's hash has the duel's part in it already
 * (the live actors' eight values, both bags, the side that left): add nothing to it. The tap is armed under ordinary
 * rules, never under 0x20.
 * _duel tells how it stands, also after its END (which is a VICTORY for everyone: the game's own word for it). From an
 * accepted _drive_duel on it says stage 0 until that duel's battle starts, never the last duel's result.
 * _duel_forfeit ends it at the game's next look: who 0 or 1 is the team that left (the other wins), 2 calls it off. It
 * may come from the accepted _drive_duel on: the duel then ends as soon as its battle begins. 1 when taken; 0 without a
 * duel, for another number, or when it is given up or decided already.
 * While a duel's battle runs a mod's auto-battle (ffxu_autobattle_*) has no takeover, and the game's own (F4) is off.
 * The duel stays a battle of six when the sharing ends before it does. */
#define FFXU_DUEL_STAGE 0x01A90005u
/* Lane mp-duel-hud-and-autolife: a character that Auto-Life brings back is not out, so a team whose last one falls with it
 * fights on. Without the flag such a team has lost the moment it falls, which is the desktop mod's rule. Both games of a
 * duel need the same: set it only when the other game is known to play by it too. */
#define FFXU_DUEL_AUTO_LIFE 1u
typedef struct ffxu_battle_duel {  /* 572 bytes */
    uint8_t team_a[3], team_b[3];  /* characters 0 to 6, one to three a team; 0xff past them */
    uint8_t given;                 /* the characters whose abilities record counts, a bit each */
    uint8_t flags;                 /* 0 or FFXU_DUEL_AUTO_LIFE */
    uint8_t shared_b[0x20];        /* team B's shared commands (its save block's +0x3d6c) */
    uint8_t bag_b[0x150];          /* its items: 0x70 IDs of 2 bytes (+0x3ecc), 0x70 counts (+0x40cc). Hashed only */
    uint8_t abilities[7][0x1c];    /* per character: HP and MP (int32_t), 8 values, 12 bytes of learnt abilities */
} ffxu_battle_duel;
int32_t ffxu_battle_sync_drive_duel(ffxu_game *g, const ffxu_battle_start *start, const ffxu_battle_duel *duel,
                                    const uint8_t *block, uint32_t block_len, uint32_t keep);
#define FFXU_DUEL_STANDS 0u /* no result yet */
#define FFXU_DUEL_A_WINS 1u
#define FFXU_DUEL_B_WINS 2u
#define FFXU_DUEL_DRAW 3u   /* also a duel called off */
#define FFXU_DUEL_A_FORFEITS 4u
#define FFXU_DUEL_B_FORFEITS 5u
typedef struct ffxu_battle_duel_state {
    uint32_t stage;   /* 0 none yet or asked for, 1 its battle loads, 2 its six are in place, 3 over */
    uint32_t result;  /* FFXU_DUEL_* */
    uint32_t forfeit; /* the team that left: 0 A, 1 B, 3 none */
    uint32_t hidden;  /* the stage's monsters, a bit for each slot: never shown, never in the battle */
} ffxu_battle_duel_state;
int32_t ffxu_battle_sync_duel(ffxu_game *g, ffxu_battle_duel_state *out);
int32_t ffxu_battle_sync_duel_forfeit(ffxu_game *g, uint32_t who);
/* Lane mp-duel-engine: what a player's team for a duel is made of. save (FFXU_BATTLE_SYNC_BLOCK bytes) gets the live
 * save block: a player's, never log it, and another player's while one is borrowed. tables (FFXU_DUEL_TABLES bytes,
 * little-endian): 256 sphere grid node kinds of 4 bytes (u16 the stats, u8 how much), 256 auto-abilities of 8 (u8
 * percent, at 2 u16 the stats, at 4 u16 flags), the game's own sums of the grid (7 * 0x1c bytes, as an ability record of
 * ffxu_battle_duel) and a u32: bit 0 the kinds were read, bit 1 the auto-abilities. An ID a table does not have has its
 * first record, as the game answers. 1 when written, 0 without a game, for a null pointer or another length. */
#define FFXU_DUEL_TABLES 3272u
int32_t ffxu_battle_sync_duel_facts(ffxu_game *g, uint8_t *save, uint32_t save_len, uint8_t *tables, uint32_t tables_len);

/* The load barrier. A driven battle always waits, loaded, at the game's load status 0x16 until _go; after _hold(1)
 * the battles this game starts itself do too (from the next one on). A READY event says it waits. There is no time
 * limit here: whoever drives it calls _go, or disarms (the battle then begins by itself, with nothing restored).
 * _go may come early, from an accepted _drive_start on. After it, under ParityV1, the START's seed is written back
 * right before the battle begins; BEGAN tells that moment. At _go bit 9 of the game's battle end status (a lost
 * battle is no game over) is made what a driven START's rules say; a battle of this game's own keeps its bit, and its
 * START carries NoGameOver (0x40) when the story set it.
 * A held battle can always be left: ffxu_request_battle_leave and _force_end, which a load and the title ask first, let
 * it go by themselves. It is no shared battle from then on (an ABANDONED event says so), begins as the game's own, and
 * the next ask ends it; its END is ABORTED. ffxu_request_devsave does the asking itself while the tap is armed: in a
 * battle it waits until the battle is left. In game over, which only the player ends, it is refused at once
 * ("err developer save refused: ..." in ffxu_request_results).
 * _hold returns 1 when done, 0 while disarmed. _go returns 1 when taken, 0 for no such battle or a second _go. */
#define FFXU_BATTLE_EVENT_READY 6u /* a held battle is loaded and waits */
#define FFXU_BATTLE_EVENT_BEGAN 7u /* it begins: a = its seed's digest now, b = 1 restored, c = 1 before any _go */
#define FFXU_BATTLE_EVENT_ABANDONED 10u /* this game asked to leave it while it was held: no shared battle any more */
int32_t ffxu_battle_sync_hold(ffxu_game *g, int32_t on);
int32_t ffxu_battle_sync_go(ffxu_game *g);

/* The menu gate: who chooses for each of the 0x1C actor slots (party and aeons 0..=0x11, monsters 0x14..=0x1b).
 * _seats sets them all, one owner byte each; count must be FFXU_BATTLE_SEATS. They count only in a shared battle (a
 * driven one, or one of this game's own under _hold), may change at any time, stay for the next battle, and go when
 * disarmed. When a turn of such a battle needs a command a POINT event says so. Its point counts how often that actor
 * came to a menu point in that turn, from 1: a Switch out and in again makes a second one. For a REMOTE or HOST actor, and for a
 * LOCAL monster, for which the game has no window, the turn then waits: no window opens. There is no time limit. If
 * the turn is nobody else's any more (its seat became LOCAL or GAME, the tap was disarmed, or the battle is not a
 * shared one now) it is handed back at the next update: the game's window opens for a party member or an aeon, and a
 * monster gets the plain command (told as a COMMAND from HERE), never the window.
 * A monster comes to its menu point only with a seat: without one (GAME) its own mind chooses, as ever. A plain command
 * (_submit) for it leaves the choice to that mind too.
 * Returns 1 when done, 0 (nothing changed) while disarmed, for another count or an unknown owner. */
#define FFXU_BATTLE_SEATS 0x1Cu
#define FFXU_BATTLE_OWNER_GAME 0u   /* as without a seat */
#define FFXU_BATTLE_OWNER_LOCAL 1u  /* this game's player */
#define FFXU_BATTLE_OWNER_REMOTE 2u /* another game's player */
#define FFXU_BATTLE_OWNER_HOST 3u   /* nobody is left for it: the host decides */
#define FFXU_BATTLE_EVENT_POINT 8u  /* a turn needs a command: a = the actor, b = its owner */
int32_t ffxu_battle_sync_seats(ffxu_game *g, const uint8_t *owners, uint32_t count);

/* The commands. A COMMAND event tells each one the player chose in the menu, in every tapped battle, and each queued
 * one given to the game: a = the actor, b = where from, c = 1 when the game took it. _command copies the bytes of the
 * event seq (the newest 256 are kept): 1 when written, 0 when there are none.
 *
 * _submit queues a command for one menu point: the point-th (from 1, as in the POINT event) of actor in turn (the
 * TURN event's number) of the running shared battle (its START's number). It may come early, up to 64 turns and 64
 * menu points ahead. One is kept for each menu point. There a queued command wins over the seat's owner; one that comes
 * while the turn waits, or while its window is open and nothing is chosen yet, is used at the next update, and the
 * window closes. What was queued for a menu point goes when that is over. block is FFXU_BATTLE_COMMAND_BLOCK bytes with
 * the actor in block[0] and at most 3 in block[3]. A null block is the plain command, which leaves the choice to the
 * game, with no gil. It alone may also be queued behind another command for the same menu point, and is used only if
 * that one is refused there: a game that is behind has the host's answer to a bad command before it met the command.
 * Returns 0 when queued, else FFXU_BATTLE_COMMAND_*.
 *
 * The rest of the block is checked at the menu point, against the battle as it is then: only what the game's own menu
 * could have given this actor now is used (its commands, items the party holds, targets the cursor offers, the gil
 * there is), for a monster one of its own record's moves. The answer is the same in every game of the battle: no
 * setting and no window of this game counts. The plain command always is one. For any other an UNFIT event tells why
 * and nothing takes its place but a plain command queued behind it: the turn goes on waiting (or the window stays), and
 * the menu point has room for another command. Who may command whom is not checked here. */
#define FFXU_BATTLE_EVENT_COMMAND 9u
#define FFXU_BATTLE_EVENT_UNFIT 11u /* a queued command was not used: a = the actor, b = why */
#define FFXU_BATTLE_UNFIT_SHAPE 1u    /* bytes the menu never sets, another number of entries than the command has */
#define FFXU_BATTLE_UNFIT_COMMAND 2u  /* not a command of this actor's now */
#define FFXU_BATTLE_UNFIT_COST 3u     /* not enough MP or overdrive, or silenced */
#define FFXU_BATTLE_UNFIT_ARGUMENT 4u /* the item, character, aeon or weapon is not to be had */
#define FFXU_BATTLE_UNFIT_TARGET 5u   /* targets the command cannot be given now */
#define FFXU_BATTLE_UNFIT_GIL 6u      /* gil for a command that takes none, or too much */
#define FFXU_BATTLE_COMMAND_FROM_MENU 0u
#define FFXU_BATTLE_COMMAND_FROM_QUEUE 1u
#define FFXU_BATTLE_COMMAND_FROM_HERE 2u /* the plain one, for a monster's turn handed back */
#define FFXU_BATTLE_COMMAND_BLOCK 0x48u
#define FFXU_BATTLE_COMMAND_NO_BATTLE 1 /* no shared battle runs, or another one */
#define FFXU_BATTLE_COMMAND_BAD 2       /* no actor's, not this actor's, over 3 entries, turn or point 0, a wrong size */
#define FFXU_BATTLE_COMMAND_LATE 3      /* its menu point is over */
#define FFXU_BATTLE_COMMAND_FULL 4      /* 256 wait for turns to come already; never for the running turn */
#define FFXU_BATTLE_COMMAND_DUPLICATE 5 /* one waits for this menu point already; never the plain one behind another */
#define FFXU_BATTLE_COMMAND_FAR 6       /* more than 64 turns or menu points ahead */
typedef struct ffxu_battle_command { /* 112 bytes */
    uint64_t seq;
    uint32_t battle;
    uint32_t turn;
    uint32_t point; /* its menu point's number; 0 in a battle that is not shared */
    uint32_t actor;
    int32_t gil;
    uint32_t from;
    uint32_t taken;
    uint32_t reserved; /* 0 */
    uint8_t block[FFXU_BATTLE_COMMAND_BLOCK];
} ffxu_battle_command;
int32_t ffxu_battle_sync_submit(ffxu_game *g, uint32_t battle, uint32_t turn, uint32_t actor, uint32_t point,
                                const uint8_t *block, uint32_t block_len, int32_t gil);
int32_t ffxu_battle_sync_command(ffxu_game *g, uint64_t seq, ffxu_battle_command *out);

/* Lane B611 (mp-battle-api): begins a battle of this game's own by its label (map << 16 | formation) at the next frame
 * boundary, on the player's own save, as a random battle: a fiend's that a mod draws, say. first_strike: 0 nobody, 1 the
 * party, 2 the monsters, -1 as the game rolls it (nothing is written then). From its START on it is any battle of this
 * game's own: it waits at the load barrier under _hold(1), else it is played at once.
 * Another player's doing may call for it at any moment, so the player must be free to act: not in a battle, a menu, a
 * movie, a pause, a room change or a screen fade, nor in a talk, a cutscene or an event's effect. Refused too without the
 * tap armed, for a label the game's own tables do not have (GAME), and while a driven start waits or another player's save
 * is borrowed (PENDING).
 * Returns 0 when accepted, else FFXU_BATTLE_REFUSED_*. All of it is looked at again at the boundary: then a REFUSED event
 * says why not, as it does when the game drops the battle before it starts (REPLACED) or has no file for it (GAME). */
int32_t ffxu_battle_sync_begin(ffxu_game *g, uint32_t label, int32_t first_strike);

/* Lane B611: on != 0 makes this game keep the rules of a shared battle, from its asking (or, for a held one
 * of this game's own, its start) to its end: the clock runs at x1 whatever ffxu_set_speed asked for (ffxu_speed still says
 * that, ffxu_speed_running says 1), the PC port's speed booster and Supercharge are off, the game's own pause does not
 * open, and ffxu_set_paused(1) is refused; a pause held already lets the game run until the battle is over. What the player
 * had comes back with the battle's end or a disarm. Off by default and after a stop, for tests that step a battle by the
 * pause. Returns 1, or 0 without a game. */
int32_t ffxu_battle_sync_enforce(ffxu_game *g, int32_t on);

/* Lane B611: a digest (FNV-1a 32) of the commands, monster moves, items and auto-abilities the game has in memory, without
 * their references to text, so it is the same in every language. Two games with the same one have the same tables. 0
 * before the game has read them, or without a game. */
uint32_t ffxu_battle_sync_data_hash(ffxu_game *g);

/* Lane B611: what the monster in slot actor (0x14..=0x1b) can do now, for a player who commands it: the moves in its
 * record, at most FFXU_FIEND_MOVES, each with its choices of targets (a bit for each slot hit), as the game's cursor would
 * offer them. Copies up to cap and returns how many there are; -1 when no such monster fights, for a null out or without
 * a game. */
#define FFXU_FIEND_MOVES 16u
#define FFXU_FIEND_SCOPE_ONE 0u
#define FFXU_FIEND_SCOPE_GROUP 1u
#define FFXU_FIEND_SCOPE_SIDE 2u
#define FFXU_FIEND_SCOPE_SELF 3u
#define FFXU_FIEND_SCOPE_NONE 4u /* no target */
typedef struct ffxu_fiend_move { /* 132 bytes */
    uint32_t id;
    uint32_t mp;      /* as the record says; a monster pays none */
    uint32_t usable;  /* 1: it can be used now */
    uint32_t scope;
    uint32_t choices; /* how many of targets are filled */
    uint32_t targets[FFXU_BATTLE_SEATS];
} ffxu_fiend_move;
int32_t ffxu_battle_sync_fiend_moves(ffxu_game *g, uint32_t actor, ffxu_fiend_move *out, uint32_t cap);

/* Lane B614 (mp-encounters): random battles as a mod may steer them. The game's own switch (g_BattleEnable) is
 * never written: a wish for none is a veto on the roll, so the game's word holds again the moment it goes,
 * whatever a script did to it meanwhile. Story battles are never touched.
 *
 * A held battle is one a step's roll asked for: the game keeps asking, and the start waits for 8 s at most. Every way
 * out of a hold is the game's own start.
 *
 * ffxu_encounters_want: flags 1 wants no random battles, 2 holds those that come, 0 is the game's own way; a call
 * without 2 lets the one held now start. It holds for 10 s after it was last said: say it every frame while it is
 * wanted. Always 1; g may be null. */
int32_t ffxu_encounters_want(ffxu_game *g, uint32_t flags);
typedef struct ffxu_encounters_state {
    uint32_t game_on;  /* the game's own switches: g_BattleEnable, and those of the field's scripts */
    uint32_t mode;     /* the player's booster: 0 none, 1 normal, 2 frequent */
    uint32_t gear_on;  /* 0 while somebody wears No Encounters (it counts in mode 1 only) */
    uint32_t off;      /* 1 while the wish for none holds */
    uint32_t hold;     /* 1 while the wish to hold them does */
    uint32_t held;     /* battles held so far in this process: another number, another battle */
    uint32_t label;    /* the held battle: map << 16 | formation; 0 when it cannot be read */
    uint32_t left_ms;  /* how long it is still held at most; 0 when none is */
} ffxu_encounters_state;
/* Returns 1, or 0 without a running game or for a null out. */
int32_t ffxu_encounters_status(ffxu_game *g, ffxu_encounters_state *out);
/* Room `room`'s random battles as the game's own tables have them now, as JSON: {"ready":false} before they are read
 * or without the archive, else "ready", "map" (the encounter map, 0 for a room without random battles) and "groups",
 * each "map" (its battle map word), "rate", "level" and "formations" ("id", "weight": the one in use on the map the game
 * rolls by now, else the shipped default). Returns the UTF-8 length, -1 on an error. */
int32_t ffxu_encounter_zone(ffxu_game *g, int32_t room, char *buf, uint32_t cap);
/* Whether the game's own tables have the battle `label` (map << 16 | formation): 1 yes, 0 no, -1 when nobody can tell
 * (no running game, or its tables are not read yet). Ask it for every label another player sent, before a
 * battle is started by it: the game's own MsBattleLabelExe takes an unknown one without a word.
 * (ffxu_battle_sync_begin asks it itself.) */
int32_t ffxu_battle_label_exists(ffxu_game *g, uint32_t label);
/* Takes the player to (room, entrance) at the next frame boundary, for a mod: ffxu_request_map_jump's checks, no title,
 * opening or game over screen, none of the leftover rooms (0 to 2, 230, 240, 321, 352), not the dead end 365, and only an
 * entrance the room's own event script has.
 * 0 (empty text) when asked for, else the UTF-8 length of the reason why not, -1 on an error. */
int32_t ffxu_field_warp(ffxu_game *g, int32_t room, int32_t entrance, char *buf, uint32_t cap);

/* Lane mp-overdrive (mod API 64): an Overdrive's mini-game in a shared battle, off by default. The game of the
 * player who commands the character (the owner) plays it and tells the result; every other game (a watcher) holds
 * the Overdrive where it asks for the result, with nothing to press, until the owner's is injected.
 *
 * ffxu_overdrive_sync_arm: on != 0 syncs every battle that starts from now on (one already running is not);
 * timeout_ms is how long a window waits for its result, 1000 to 600000, or 0 for 60000. Returns 1, or 0 without a
 * game or for another timeout. on == 0 ends it (always 1): what is held is let go of at once.
 * While armed, say ffxu_overdrive_sync_heartbeat every frame, the paused ones too: after 10 s without it the sync
 * ends by itself. */
int32_t ffxu_overdrive_sync_arm(ffxu_game *g, int32_t on, uint32_t timeout_ms);
int32_t ffxu_overdrive_sync_heartbeat(ffxu_game *g);
/* Who plays the windows that open: the seats of set_local_actors (the default), every one here, or none here.
 * Returns 1, or 0 for another number. */
#define FFXU_OVERDRIVE_ROLE_SEATS 0u
#define FFXU_OVERDRIVE_ROLE_OWNER 1u
#define FFXU_OVERDRIVE_ROLE_WATCHER 2u
int32_t ffxu_overdrive_sync_set_role(ffxu_game *g, uint32_t role);
/* The characters this game's player commands: bit 0 Tidus to bit 6 Rikku. Returns 1, or 0 for a bit past them. A
 * window held for a character that comes to this game is decided here: a miss, FFXU_OVERDRIVE_FROM_HANDOVER; held
 * reels are this player's to stop. */
int32_t ffxu_overdrive_sync_set_local_actors(ffxu_game *g, uint32_t mask);
/* The running battle is shared no longer: what is held is let go of and the rest is played as ever. Still armed for
 * the next battle. ffxu_request_battle_leave and _force_end do the same. Always 1. */
int32_t ffxu_overdrive_sync_release(ffxu_game *g);

/* Another player's result for window seq of chr in the synced battle `battle` (ffxu_overdrive_state). It may come
 * before the window does; it is applied where the Overdrive asks for it. Every field is checked here.
 * limit: chr 0 Tidus, 2 Auron or 5 Lulu; count 0 (a miss) to 16; x the time left and y the limit, both finite.
 * reel: chr 4 Wakka; 12 symbols, four spins of three (Element, Attack, Status, Aurochs Reels): each spin three of
 * 0..10, or three 0xff when it did not run, and at least one ran; time and start finite; the 68 brnd words the
 * owner's game had. The spin of the reels that are up here must have run: else INVALID, or when it came before them
 * it is dropped as they open.
 * A result that came before its window counts though the character has come to this game by then. */
#define FFXU_OVERDRIVE_TAKEN 1
#define FFXU_OVERDRIVE_NOT_NOW 0      /* no such battle is synced (or no game) */
#define FFXU_OVERDRIVE_INVALID (-1)   /* no mini-game gives that, or not the reels that are up here */
#define FFXU_OVERDRIVE_NOT_REMOTE (-2) /* this game plays that character */
#define FFXU_OVERDRIVE_LATE (-3)      /* that window has its result: the first one counts */
#define FFXU_OVERDRIVE_TOO_EARLY (-4) /* more than 4 windows ahead of this game */
int32_t ffxu_overdrive_sync_inject_limit(ffxu_game *g, uint32_t battle, uint32_t chr, int32_t seq, int32_t count,
                                         float x, float y);
int32_t ffxu_overdrive_sync_inject_reel(ffxu_game *g, uint32_t battle, uint32_t chr, int32_t seq,
                                        const uint8_t *symbols, float time, float start, const uint32_t *brnd);

typedef struct ffxu_overdrive_state {
    uint32_t armed;
    uint32_t running;       /* 1 while a battle that started armed runs */
    uint32_t battle;        /* its number in this process, from 1; the newest one's after it */
    uint32_t role;
    uint32_t local_actors;
    uint32_t timeout_ms;
    int32_t chr;            /* the open window's character, -1 for none */
    int32_t seq;            /* its number: that character's windows in this battle, from 1 */
    uint32_t remote;        /* 1 when another player plays it */
    uint32_t open_ms;       /* how long it is up */
    uint32_t queued;        /* results that wait for their window */
    uint32_t events;        /* the newest event's id (its low 32 bits): nothing to read while it stands still */
} ffxu_overdrive_state;
/* Returns 1, or 0 without a game or for a null out. */
int32_t ffxu_overdrive_sync_status(ffxu_game *g, ffxu_overdrive_state *out);

#define FFXU_OVERDRIVE_EVENT_OPEN 1u
#define FFXU_OVERDRIVE_EVENT_RESULT 2u
#define FFXU_OVERDRIVE_FROM_PLAYER 1u   /* played here: this game's to send */
#define FFXU_OVERDRIVE_FROM_OWNER 2u    /* injected */
#define FFXU_OVERDRIVE_FROM_TIMEOUT 3u  /* nobody's in time */
#define FFXU_OVERDRIVE_FROM_RELEASE 4u  /* the sharing ended */
#define FFXU_OVERDRIVE_FROM_HANDOVER 5u /* the seat came to this game: this game's to send */
typedef struct ffxu_overdrive_event {
    uint64_t id;            /* from 1, never reused in this process */
    uint32_t kind;
    uint32_t battle;
    uint32_t update;        /* the game update */
    uint32_t chr;
    int32_t seq;
    uint32_t remote;        /* 1: another player's window */
    uint32_t from;          /* RESULT: FFXU_OVERDRIVE_FROM_*. The rest is a result's too: */
    int32_t count;
    float x, y;             /* the time left and the limit (the reels' time and start) */
    uint8_t symbols[12];    /* the reels' */
    uint32_t brnd[68];      /* the reels': the words as they were when the reels stopped */
    uint32_t reserved;      /* 0 */
} ffxu_overdrive_event;
/* Copies up to max events with id > after into out, oldest first, and into *lost (may be null) how many after
 * `after` are gone already (the newest 32 are kept). Returns the events copied, 0 without a game, -1 for a null
 * out. No allocation. */
int32_t ffxu_overdrive_sync_events(ffxu_game *g, uint64_t after, ffxu_overdrive_event *out, uint32_t max,
                                   uint64_t *lost);

/* Lane mp-scene-actors: characters of the field room lent to a mod, posed by it and given back, and the
 * player's own character hidden (a friend's scene shown here; walking as somebody of the room). Off by
 * default. The game's thread applies a pose right before its own step of the characters, once a world tick,
 * and the last pose holds until the next one. While a character is lent its script neither moves nor turns
 * it, and it cannot be talked to or bumped into; what the script wants for it meanwhile is what it gets back.
 * Its own motion waits beside the pose's: a script that waits for its end waits until it is given back, and
 * then it goes on from the very frame, in the part of it and with the rounds it had.
 *
 * Everything goes back by itself, and the leader is seen again: at a room change, a battle, when the player
 * loses the control (a scene, a talk, a game menu), at the title, and after 10 s without any of these calls
 * (ffxu_scene_actors_beat is enough). A character the game frees is no longer lent.
 *
 * Every call: 1 when done, 0 without a game or when refused (ffxu_last_error says why). */
#define FFXU_SCENE_ACTORS_MAX 48u /* lent at once */
#define FFXU_POSE_HIDE 1u  /* hide it */
#define FFXU_POSE_SHOW 2u  /* show it, also when its script hides it; neither: as its script has it */
#define FFXU_POSE_FRAME 4u /* frame is given */
#define FFXU_POSE_CLIP 8u  /* clip_start and clip_end are given: only that part of the motion plays */
#define FFXU_POSE_LOOPS 16u /* loops is given */
#define FFXU_POSE_GAIT 32u /* gait is given */
typedef struct ffxu_actor_pose {
    uint32_t slot;
    float x, y, z;      /* the game's own coordinates, at most 1e5 from 0 on each axis */
    float yaw;          /* radians, at most 4 pi from 0 */
    uint32_t motion;    /* character << 16 | number; 0 keeps the one it has. Not loaded here: keeps it too */
    int32_t frame;      /* 8.8 fixed; set once a pose, when it is inside what plays */
    int32_t clip_start, clip_end; /* 8.8 fixed; the end is one past the last value. What lies past the motion's
                         * own end is left out; a part with none of its frames is the whole motion */
    int32_t loops;      /* rounds left, 0 for ever; 0 to 32767. After the last one it stands on the last whole frame */
    float gait;         /* 0 to 200, a motion speed (ffxu_player_gait): its own stand, walk or run for it, where
                         * motion is 0 or not loaded */
    uint32_t flags;     /* FFXU_POSE_* */
} ffxu_actor_pose;
/* Asks for the character in slot (0 to 127, its place in g_ChrArray: Actor.Slot) whose model number is key
 * (Actor.Id). Refused: another model there, the player's own, one that is carried or no person, one the
 * game animates by itself, and outside a field room the player walks in. */
int32_t ffxu_scene_actor_borrow(ffxu_game *g, uint32_t slot, uint32_t key);
/* A refused pose changes nothing: the last one holds. */
int32_t ffxu_scene_actor_pose(ffxu_game *g, const ffxu_actor_pose *pose);
int32_t ffxu_scene_actor_release(ffxu_game *g, uint32_t slot);
/* leader != 0 also shows the leader. */
int32_t ffxu_scene_actors_release_all(ffxu_game *g, int32_t leader);
/* on != 0: the player's own character and what he carries are not drawn. He still walks, and doors, talks
 * and encounters find him. on == 0 is never refused. */
int32_t ffxu_scene_leader_hide(ffxu_game *g, int32_t on);
/* Returns 1 while anything is lent or hidden. */
int32_t ffxu_scene_actors_beat(ffxu_game *g);
#define FFXU_SCENE_ACTOR_HELD 1u      /* the game's thread has it (else: asked for) */
#define FFXU_SCENE_ACTOR_POSED 2u     /* it was posed */
#define FFXU_SCENE_ACTOR_NO_MOTION 4u /* the motion last asked for is not loaded in this room */
typedef struct ffxu_scene_actor { uint32_t slot, key, flags; } ffxu_scene_actor;
#define FFXU_SCENE_END_NONE 0u
#define FFXU_SCENE_END_ROOM 1u    /* a room change */
#define FFXU_SCENE_END_BATTLE 2u
#define FFXU_SCENE_END_CONTROL 3u /* the player lost the control: a scene, a talk, a menu */
#define FFXU_SCENE_END_NO_FIELD 4u
#define FFXU_SCENE_END_SILENCE 5u /* 10 s without a call */
#define FFXU_SCENE_LEADER_ASKED 1u /* he is to be hidden */
#define FFXU_SCENE_LEADER_BY_US 2u /* he is hidden now, and only by this: the game would show him */
typedef struct ffxu_scene_actors {
    uint32_t count;          /* characters lent */
    uint32_t leader_hidden;  /* FFXU_SCENE_LEADER_* */
    uint32_t ended, ends;    /* why everything last went back by itself, and how often it did */
} ffxu_scene_actors;
/* Writes the state, and up to max lent characters into rows (null with max 0). */
int32_t ffxu_scene_actors_state(ffxu_game *g, ffxu_scene_actors *out, ffxu_scene_actor *rows, uint32_t max);

#endif
