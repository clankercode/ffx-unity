mod abi;
mod aeon_preview; // lane B189 (aeon-preview): the Summon list's aeon status card
mod abilities; // lane B152 (abilities-page): Triangle-menu Abilities page state
mod ability_curator; // lane B431 (ability-unlearn): Ability Curator rules and typed edit
mod ap_share; // optional full-party AP share at battle end
mod arena; // lane B289 (arena-ui): Monster Arena / sa_menu (slot 0xb) reader
pub mod arena_captures; // lane B289 (arena-ui; shared with B291): Monster Arena capture counts reader
mod arena_names; // lane B506 (arena-helper): the keeper screens' area/group names from help/mon_boku
mod atel_breaks; // lane B73 (atel-breaks): story-progress / storage-0 watch and 0x40 breakpoints
mod atel_shadow; // lane C2 (atel-vm): the record the C# Atel VM replays, only under --shadow
mod atel_stall;
mod atel_view; // lane B68 (atel-view): script disassembly and live worker sampling
mod forced_paths; // lane B579 (sin-forced-paths): which event lines force the player's direction
mod audio;
mod autobattle; // lane B432 (smart-autobattle): battle-pad takeover & command inspection for Lua API 31
mod battle;
mod battle_cameras; // lane B52 (battle-cameras)
mod battle_routes; // lane B598 (mp-native-routes): the six battle functions the multiplayer sync hooks
mod battle_sync; // lane B603 (mp-battle-tap): what a shared battle needs to know, observed
mod buses; // lane B24 (audio-buses)
mod calc_element; // lane B195 (cutscene-smooth): native fast path for Ch_CalcElement (0x00832760)
mod classic;
mod cloister; // lane B33 (cloister-skip)
mod completionist; // lane B400 (completionist): read-only completion state for Lua API 44
mod cloth_bind; // lane B209 (load-prefetch): the cloth bind's InsideTriangle off the executor's call path
mod cloth_note;
mod devboot; // lane B490 (devboot-sphere-totals): the sphere grid's totals rebuilt after the developers' boot loader
mod dream; // lane B23 (screen-passes)
mod fast_verify; // review of B195: --fast-paths-verify compares the fast paths with the game's functions
mod editor_mod; // lane B138 (kernel-text-editor): the editor backend every editor shares
mod kernel_editor; // lane B138 (kernel-text-editor)
mod text_editor; // lane B138 (kernel-text-editor)
mod enemy_editor; // lane B134 (enemy-editor): enemies and formations editor backend
mod file_mods; // lane B134 (enemy-editor): boot-time file mods and live file overrides
#[cfg(test)]
mod test_support; // lane B138: game-gated tests print a SKIP line tools/native.sh counts
mod shatter; // lane B23 (screen-passes)
mod entry; // lane B512 (battle-entry-effect): the story battles' entry effect
mod encounter_gate; // lane B614 (mp-encounters): random battles as a mod may steer them
mod encounters;
mod esc;
mod flash;
mod fmod_trace;
mod cursor_sound; // lane B476 (menu-cursor-sound): the game's cursor sound, one per move the player makes
mod menu_select; // lane menu-instant-select: a game menu's cursor put on a row in one step
mod formation; // lane B117 (formation): Triangle-menu Formation page state
mod blitz; // lane B154 (blitz-ui): blitzball match state
mod blitz_scorers; // lane B384 (blitz-top-scorers): league & tournament top scorers
mod blitz_tech_menu; // lane B389 (blitz-tech-menu): bltz0200 Set Techs menu state
mod blitz_techcopy; // lane B283 (blitz-techcopy): optional auto Tech Copy
mod equipment; // lane B153 (equipment-page): Triangle-menu Equipment page state
mod equipment_table; // lane B449 (auto-sale-marks): g_Equipment as the newest update left it, for the gear-arrival watch
mod extra_menus; // lane B196 (aeon-tutorial): aeon/customise/unnamed menu slots
mod party_picker; // lane B150 (party-picker): the Triangle menu's character selects
mod fxevents;
mod fxglow;
mod fxtopology;
mod fxowner;
mod game;
mod heading; // lane B39 (first-person-turn)
mod items; // lane B151 (items-page): Triangle › Items page state
mod status_overdrive; // lane B162 (status-page): Triangle › Status & Overdrive pages state
mod hidden; // lane B69 (hidden-power): the game's picture work stops while minimized
mod hook_census; // lane B255 (hook-census): opt-in per-hook fire counts across every table hook
mod host_cost; // lane N3 (host-cost): where a frame's time goes
mod speed_up; // lane B351 (sins-speed): game speed above x1 folds ticks in every room, as the booster does
mod input_timing; // lane B333 (double-input-speed): real-time input repeat clock and TOGetPadStatus edge continuity
mod input_trace; // lane B333 (double-input-speed): opt-in per-update pad trace
mod load_stalls; // lane B206 (load-stalls): boot and room-load main-thread stall fixes
mod keys;
mod layer_state; // lane B164 (water-edges): 2D layer runtime alpha, offset/scale, UI prerender flags
mod cheats; // lane B290 (mod-actions): grant AP at the frame boundary
mod save_borrow; // lane B601 (mp-save-borrow): the guest's own save during a shared battle, and the writer guard
mod save_editor; // lane B416 (save-editor-1): live save-block reader and typed edit queue
mod soundtrack; // lane B517 (soundtrack-toggle): Arranged/Original music switch
mod map_jump; // lane B66 (room-warp)
mod room_flags; // lane B445 (room-flags): save-byte flags that gate a room's doors, gates and lifts
mod media;
mod message_text;
mod movie_eof;
mod minigame; // lane B163 (small-fixes): the game's timed mini-games, for game speed ×1
mod mix; // lane B421 (mix-tracker): Rikku's Mix recipe table, live Mix observer, and item inventory snapshot
mod lightning; // lane B248 (thunder-plains): the Thunder Plains' lightning dodges
mod player_gait; // lane B599 (mp-field-read): the player character's own motion speed
mod scene_actors; // lane mp-scene-actors: field characters lent to a mod, the leader hidden
mod magic_urn; // lane B516 (magic-urn-helper): the live pick of the Magic Urn battles (m202/m255 shared storage)
mod ronso; // lane B270 (ronso-hint): Kimahri's Ronso Rages and enemy Lancet learn commands
mod rwtt; // lane B354 (ground-effects): Render World To Texture camera state observer
mod capture; // lane B291 (capture-helper): arena captures, Capture weapons, enemy arena fiends (shared with B289)
mod msg_skip; // lane B98 (msg-skip): fast unvoiced message dismiss
mod voice_cue; // lane B510 (voice-line-missing): a line whose window closes before its start is released
mod orbit_camera; // lane B380 (airship-navmap): ambient polar camera orbits at x1 speed independent of game speed
mod cutscene_skip; // lane B344 (cutscene-skip-fast): the skip's Confirm, one press per two game updates
mod overdrive; // lane B28 (battle-polish)
mod overdrive_sync; // lane mp-overdrive (API 64): an Overdrive's mini-game in a shared battle
mod parts; // lane B22 (baaj-models)
mod primers; // lane B297 (minimap-fixes): the Al Bhed primers placed in the rooms
mod jecht_spheres; // lane B436 (jecht-sphere-map): the Jecht Spheres placed in the rooms
mod sphere_grid; // lane B32 (sphere-grid)
mod platform;
mod scene_thunks; // lane B220 (farplane-stop): g_PhyreScene map-object thunks + call-target census
mod sensor; // lane B48 (sensor)
mod aeon_place; // lane B576 (battle-leftovers): every aeon stands on one of its stage's aeon spots
mod summon_trace; // lane B434 (evrae-summon-stuck): --summon-trace command-state trace
mod summon_wait; // lane B434 (evrae-summon-stuck): a summoner's approach that cannot arrive ends after a bound
mod shop; // lane B102 (shop)
mod skeleton_bounds; // lane B195 (cutscene-smooth): native fast path for updateBoundsFromSkeleton
mod snapshots;
mod spoil_gear; // lane B182 (menus-2): the results screen's gear won, with abilities
mod state;
mod stretch;
mod talk_targets; // lane B70 (click-to-move)
mod texanim; // lane B19 (room-animations)
mod char_texanim; // lane B324 (cid-tears): per-character texture animation overlay layers
mod tex_audit; // lane B112 (texture-high): opt-in cluster texture size logger
mod vfx_actors; // lane B181 (battle-visuals-2): VFX-drawn / mesh-alpha characters (aeon KO/dismiss/summon)
mod mesh_matrices; // lane B419 (mimic-look): off-world character slots and graphicAddMeshMatrix draws
mod actor_hsv; // lane B193 (petrify-look): per-character HSV pass state and Petrify (stone) status
mod vfx_cull; // lane B110 (kilika-road): bypass field-effect camera cull in own cameras
mod world_skip; // lane N3 (host-cost): the game's unseen world draw skipped
mod world_audit; // lane N3 (host-cost): the world skip's proof, only with FFXU_AUDIT
