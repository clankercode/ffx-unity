ready 37a9c7522

# B255 hook-census: report

Audited every game-address hook in `native/ffx-unity-core/src/` (150 registration sites across 129 unique pre-fix addresses plus `atel_breaks::debug_hook`) against pinned `upstream/ffx-rust` (`0bdfabe`). **121** addresses are always reached through `ffx-host`'s table, **1** is `no` (`0x0076c320`, unported dead chain), and **7** are `partly` (skipped by `ffx-script::native::find` or intra-crate direct Rust calls). Fixed all 5 actionable bypasses, added an opt-in per-hook fire counter (`--hook-census` / `FFXU_HOOK_CENSUS=1`), and documented the upstream mechanism in `docs/upstream/ffx-rust-hook-table-bypass.md`.

## Fixes & Tests

1. **Pickups window open (`abi/pickups.rs:60,494`) — `0x00858b50` (`Native_MsgOpen`, exact B254 class):** `ffx-script` runs `Native_MsgOpen` directly in Rust (`native_msg.rs:769,341`), skipping the table for script `0x006a` opens; only `reward_window` and `ffx-menu` hit the table. Moved hook to `TOOpenWindowAndMessage` (`0x008ade10`), which `native_msg_open` calls through the table (`native_msg.rs:149`), fixing reused-window un-hiding.
   - Test: `abi/pickups/tests.rs:328` `script_native_msg_open_still_reaches_pickup_hook` (via `test_support::test_exec`). Failed on old hook: `left: 0, right: 1` (reused window stayed hidden).
2. **Message skip confirm poll (`msg_skip.rs:48,471,691`) — `0x008b7ca0` (`TOGetMessageStatus`):** `TOIsMessageStatus3Pressed` (`0x008b8530`) calls `message_status` directly in Rust (`ffx-system/src/window.rs:267`). Also chained `0x008b8530` to return `0` while the window is held.
   - Test: `msg_skip.rs:1472` `status3_pressed_respects_held_window_lock`. Failed on old hook: `left: 1, right: 0` (leaked confirm during lock).
3. **Atel shadow tracing (`atel_shadow.rs:54-60,119-123,228-295`) — `0x008641e0` (`Script_Run`) & `0x008653f0` (`AtelDecodeSignal`):** `AtelDecodeCommand` (`0x008641c0`), `Atel_CtrlStart` (`0x008683e0`), and `Atel_RequestBattleEndEntries` (`0x0086e8d0`) call `script_run` / `atel_decode_signal` directly (`helpers.rs:1066,1073,1095,4011`). Chained all three.
   - Test: `atel_shadow.rs:750` `direct_rust_script_callers_are_recorded`. Failed on old hook: `got []` (0 recorded entries).
4. **Load-trace sync count (`load_stalls.rs:1677,1780-1790`) — `0x0082a5e0` (`Ch_ReadSync`):** `Ch_BlkGetHandle` calls `ch_read_sync` directly (`ffx-chara/src/handle.rs:1393,1401`). Added `IN_READ_SYNC` guard and counted direct calls via `t_cd_sync` (`0x0076c490`) when inside `Ch_Allocate2`.
   - Test: `load_stalls.rs:2429` `direct_ch_read_sync_inside_alloc2_is_counted`. Failed on old hook: `left: 0, right: 1`.
5. **Dead `CDfileSize_CD` chain (`file_mods.rs:36,341-346`):** `0x0076c320` is absent from `ffx_host::ports::table()` (PC uses `CDfileSize_PC` `0x00a428a0`). Removed dead chain and changed `OPEN_FILE`/`CD_FILE_SIZE_PC` to `assert!(table.chain(...))`.
   - Test: `file_mods.rs:668` `host_table_exposes_file_mod_hook_targets` guards `CD_FILE_SIZE_CD` absence and asserts both live chains.
- **2 benign `partly` sites left as-is (documented in upstream note):** `0x008b6b70` (`TOGetControlPadStatus`, skipped only by menu-only `TOControlMessageWindowForMenu` where `msg_skip` is ineligible) and `0x0086c8b0` (`Atel_WindowsBusy`, skipped only by event-init `AtelExecCtrlEventInit` outside `msg_skip`'s pass).

## Guard & Live Hook Counts

`hook_census.rs` (wired in `game.rs:440,991,1137`, `ffxu_hook_census_dump` in `ffx_unity_core.h`, docs in `docs/dev-tools.md`) diffs `Table` across every module's boot registration, wraps each hooked address in an outer atomic counter (0 cost when off), and prints per-address counts + `ZERO (N)` at quit. Unit test: `hook_census::tests::tracker_counts_chain_wrap_and_register_and_flags_zeros`.

Live runs on `x-boss` (`--headless --hook-census --assume-focus`, 83 default-armed addresses):
- **Devsave 7** (`--selftest-pose`, `.scratch/hook-census/live-save7.log`): 45 fired, 38 zero.
- **Devsave 53** (`--selftest-pose`, `.scratch/hook-census/live-save53.log`): 46 fired, 37 zero (`0x0071a4e0` fired 572×).
- **Battle `8,0,0`** (`--selftest-battle --devsave=7 --battle=8,0,0`, `.scratch/hook-census/live-battle.log`): 51 fired, 32 zero (`0x00639470` 106×, `0x00656940` 46×, `0x007fc2e0` 11×, `0x008864b0` 151×, `0x008b7ca0` 151×, `0x0071a4e0` 4421×).

All 32 hooks that stayed `0` in all three runs are scene/feature-unreached (0 skipped):
- **FMV playback (9):** `0x00409680`, `0x004096e0`, `0x00a27170`, `0x00a273b0`, `0x00a278f0`, `0x00a27ee0`, `0x00a27f20`, `0x00a28430`, `0x00a3dd90` (no FMV played).
- **Save write / sphere (3):** `0x006f0510`, `0x006f0860`, `0x0088e800` (no save written or save sphere used).
- **Dialog / pickups / battle end (7):** `0x00798b70`, `0x00798fd0`, `0x007ab910`, `0x008ade10`, `0x008b6b70`, `0x008b8530`, `0x008bda60` (no chest/dialog opened; `--selftest-battle` exits after first damage numbers before victory).
- **Walking / scene-specific VFX & shaders (12):** `0x00466da0` (texture reload), `0x005903a0` (3D LUT tex), `0x00638f50`/`0x00638f80` (Farplane map-object thunks), `0x0063b810` (actor mesh alpha), `0x0063df70` (dream overlay), `0x00640100`/`0x00643340` (status HSV tint), `0x0071c0b0` (VU1 O-shape VFX), `0x007fb740`/`0x0080b520`/`0x008866b0` (walk/footstep/opus cues; leader stood still).
- **Intentional FFXU fast-path latch (1):** `0x0067e6c0` (`MenuManager_SetUpAllMenuInstance`) absorbed by `load_stalls.rs` Fix 4b (`0x0067faa0`, fired 57/58/223×) while geometry count is 0.

## Checks & Notes

- `tools/native.sh clippy`: PASS (0 warnings, 5.57 s).
- `tools/native.sh test`: PASS — **634 passed, 0 failed, 4 ignored** (0 game-gated skipped).
- `tools/unity.sh check`: PASS (`FFXU compile ok`; no C# edited).
- `python3 -I tools/check-privacy.py`: PASS (`privacy: clean`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hook-census tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, median / worst mean RGB diff **6.920 / 9.187** (save 7: 9.187, save 15: 6.920, save 27: 6.683).
- **Owner check:** Field item/chest pickup toasts (especially a second pickup reusing window 0) still hide the native box cleanly, fast message skip stays locked during dialogue confirm polls, and `docs/upstream/ffx-rust-hook-table-bypass.md` is ready for an upstream decision.
- **Scratch kept:** `.scratch/hook-census/{STATE.md,census-table.md,summarize_hooks.py,live-save7.log,live-save53.log,live-battle.log}`.

## Census Table

| Address | Name | FFXU module | Reached | Evidence |
| --- | --- | --- | --- | --- |
| `0x00405e20` | `zlib_uncompress` | load_stalls.rs (fast) | yes | ffx-system/src/m5a_vfs.rs:515; live 1740/1937/2170 |
| `0x00409680` | `vpx_codec_decode` | media.rs (wrap) | yes | ffx-pcui/src/l9_video.rs:52 |
| `0x004096e0` | `vpx_codec_get_frame` | media.rs (wrap) | yes | ffx-pcui/src/l9_video.rs:53 |
| `0x0042f520` | `FFXApplication_animate` | esc.rs, hidden.rs, host_cost.rs(opt) | yes | ffx-prender/src/p6_appframe.rs:179, clock.rs:740; live 59/60/225 |
| `0x0042f930` | `FFXApplication_render` | host_cost.rs (opt) | yes | ffx-prender/src/p6_appframe.rs (vtable 8) |
| `0x0042fb80` | `Phyre_PhyreMalloc` | load_stalls.rs (fast) | yes | ffx-glue-other/src/h4_d1.rs:181; live 29028/32623/34980 |
| `0x00431850` | `Phyre_PMutex_lockInner` | load_stalls.rs (trace) | yes | ffx-host/src/clock.rs:876 |
| `0x0043c160` | `applyDefaultBufferWithValidation` | load_stalls.rs (fast+trace) | yes | ffx-panim/src/m5p_anim_arrays.rs:24; live 8108/10657/10345 |
| `0x00465ab0` | `loadClusterTextures` | load_stalls.rs (fast+trace), tex_audit.rs(opt) | yes | ffx-pload/src/cluster.rs:83; live 589/555/710 |
| `0x00466da0` | `reloadClusterTextures` | load_stalls.rs (fast) | yes | ffx-prender/src/h2_more8.rs:82 |
| `0x004d6c00` | `PParameterBuffer_VisitChildren` | load_stalls.rs (fast) | yes | ffx-pload/src/m5_static_init_ab.rs:3588; live 3439/5522/5077 |
| `0x004f96a0` | `updateBoundsFromSkeleton` | skeleton_bounds.rs | yes | ffx-prender/src/glue4.rs:27; live 216/144/875 |
| `0x00561a20` | `PVertexBufferD3D11_create` | cloth_note.rs | yes | ffx-prender/src/h1_small4.rs:197; live 66/66/66 |
| `0x00562e00` | `PDynamicBufferD3D11_mapForRead` | cloth_note.rs | yes | ffx-prender/src/h3_glue67.rs:20; live 18/230/18 |
| `0x0057a280` | `Fixup_FindMember` | load_stalls.rs (fast) | yes | ffx-pload/src/p1_pointers.rs:35; live 77741/117032/99048 |
| `0x0057a320` | `fixupDataPointers` | load_stalls.rs (fast) | yes | ffx-pload/src/p1_body.rs:45; live 589/555/710 |
| `0x0057a6b0` | `Cluster_ApplyPointerFixups` | load_stalls.rs (fast+trace) | yes | ffx-pload/src/p1_body.rs:44; live 589/555/710 |
| `0x0057acd0` | `Cluster_ApplyPointerArrayFixups` | load_stalls.rs (fast) | yes | ffx-pload/src/p1_body.rs:43; live 589/555/710 |
| `0x0057bce0` | `loadCluster` | load_stalls.rs (trace) | yes | ffx-pload/src/p1_loader.rs:517 |
| `0x0057dd30` | `PStreamReader_readExact` | load_stalls.rs (fast) | yes | ffx-pload/src/m5p_registry_b.rs:2026; live 7504/6700/9518 |
| `0x0058fc20` | `PTexture2DD3D11_CreateDeviceTexture` | load_stalls.rs (fast+trace), tex_audit.rs(opt) | yes | ffx-pload/src/m5p_registry_load_a_bp3.rs:56; live 418/364/511 |
| `0x005903a0` | `PTexture3DD3D11_create` | load_stalls.rs (fast) | yes | ffx-pload/src/m5p_registry_load_a_bp3.rs:66 |
| `0x00590800` | `PTextureCubeMapD3D11_create` | load_stalls.rs (fast) | yes | ffx-pload/src/cluster.rs:316; live 1/1/2 |
| `0x005947d0` | `PRenderInterface_getTextureQuality` | load_stalls.rs (fast) | yes | ffx-pload/src/m5p_registry_load_a_bp3.rs:19; live 396/343/488 |
| `0x005b6af0` | `PRenderer_flip` | host_cost.rs (opt) | yes | ffx-prender/src/glue6.rs:172 |
| `0x005b9a90` | `PRendererBase_renderMeshInstance` | hidden.rs, world_skip.rs(opt) | yes | ffx-glue-other/src/h4_h8.rs:27; live 1761/1873/25032 |
| `0x00607f40` | `PStreamFileWin32_openFile` | file_mods.rs (+ffx_host::mods) | yes | ffx-pload/src/stream.rs:35; live 1099/1062/1296 |
| `0x0061bfe0` | `BigFileStream_readVFile` | load_stalls.rs (trace) | yes | ffx-system/src/m5a_assets.rs:175 |
| `0x00627940` | `PApplication_frame` | host_cost.rs (opt) | yes | ffx-pother-b/src/m5p_framework_input_frames.rs:17 |
| `0x00638f50` | `PhyreScene_resetMapObjects_thunk` | scene_thunks.rs (register) | yes | ffx-prender/src/m5m_b.rs:97,600 |
| `0x00638f80` | `PhyreScene_linkMapObjects_thunk` | scene_thunks.rs (register) | yes | ffx-prender/src/m5m_b.rs:98,597 |
| `0x00639470` | `graphicBrokenScreenInitBlockData` | shatter.rs | yes | ffx-vfx/src/opus.rs:7520; live 0/0/106 |
| `0x0063a810` | `graphicChrInstGetClothVertexBuffers` | cloth_note.rs, load_stalls.rs(trace) | yes | ffx-chara/src/handle.rs:1833; live 2/15/2 |
| `0x0063b810` | `graphicChrInstSetMeshAlpha` | vfx_actors.rs | yes | ffx-vfx/src/opus.rs:13407 |
| `0x0063d370` | `graphicChrRegistToInstantiate` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:911 |
| `0x0063df70` | `graphicDrawDream` | dream.rs | yes | ffx-sg/src/control.rs:643 |
| `0x0063eee0` | `graphicDrawUIElement` | dream.rs | yes | ffx-field/src/abmap_draw.rs:986; live 435/476/3519 |
| `0x00640100` | `graphicEnableHSV` | actor_hsv.rs | yes | ffx-chara/src/texture.rs:271 |
| `0x006427f0` | `graphicProcessPs2DataLoadingCb` | load_stalls.rs (verify) | yes | ffx-sg/src/cdread.rs:588 |
| `0x00642c00` | `graphicRenderLoadingScreen` | load_stalls.rs (fast+trace) | yes | ffx-sg/src/cdread.rs:587; live 165/180/167 |
| `0x00643340` | `graphicSetHSVParam` | actor_hsv.rs | yes | ffx-chara/src/texture.rs:270 |
| `0x006484d0` | `SaveDataPreDebugSave` | abi/saves.rs (cfg(test)) | yes | ffx-menu/src/start.rs:624 |
| `0x00648ff0` | `TrophyGetError` | game.rs | yes | ffx-prender/src/h3_glue44.rs:13; live 122/124/454 |
| `0x00650670` | `PhyreScene_DrawMostVFX` | fxglow.rs, hidden.rs, world_skip.rs(opt) | yes | ffx-prender/src/h3_glue62.rs:29; live 58/59/224 |
| `0x00653600` | `PhyreScene_RenderShadow` | hidden.rs | yes | ffx-prender/src/h3_glue62.rs:28; live 58/59/224 |
| `0x00656940` | `PhyreScene_addVFXDrawEvent` | vfx_actors.rs | yes | ffx-glue-other/src/m5v_a.rs:103; live 0/0/46 |
| `0x00660400` | `PhyreScene_isOpeningScreenPlaying` | flash.rs (wrap) | yes | ffx-prender/src/h3_glue44.rs:44; live 2/2/2 |
| `0x0067e6c0` | `MenuManager_SetUpAllMenuInstance` | load_stalls.rs (fast+trace) | yes | ffx-glue-other/src/menu.rs:487 (absorbed by Fix 4b latch when idle) |
| `0x0067faa0` | `MenuManager_UpdateMenu` | load_stalls.rs (fast) | yes | ffx-prender/src/glue2.rs:99; live 57/58/223 |
| `0x00691660` | `AsyncLoadManager_loadCluster` | load_stalls.rs (trace) | yes | ffx-glue-other/src/frames.rs:634 |
| `0x006918b0` | `AsyncLoadManager_registAsyncLoadTask` | load_stalls.rs (trace) | yes | ffx-glue-other/src/h4_c3.rs:169 |
| `0x006d4e20` | `BrokenScreenEffect_captureFrame` | shatter.rs | yes | ffx-prender/src/h3e_util.rs:100; live 59/60/225 |
| `0x006d5680` | `BrokenScreenEffect_render` | shatter.rs | yes | ffx-prender/src/h3e_util.rs:102; live 58/59/224 |
| `0x006f0510` | `SaveDataManager_debugSave_Internal` | abi/saves/guard.rs | yes | ffx-system/src/m5a_savedata2.rs:89 |
| `0x006f0860` | `SaveDataMachine_WriteFile` | abi/saves/guard.rs | yes | ffx-system/src/m5a_savedata.rs:931 |
| `0x006fa300` | `Fmod_PushCommand` | media.rs (wrap), fmod_trace.rs(opt) | yes | ffx-sound/src/fmod.rs:18; live 65/65/724 |
| `0x006fa500` | `FmodManager_registCommandSync` | fmod_trace.rs (opt) | yes | ffx-sound/src/fmod.rs:21 |
| `0x006fa700` | `FmodManager_tick` | fmod_trace.rs (opt) | yes | ffx-host/src/clock.rs:997 |
| `0x006fa7e0` | `FmodManager_flushCommands` | fmod_trace.rs (opt) | yes | ffx-prender/src/wp5_hot.rs:364 |
| `0x007070d0` | `FfxFmod_soundLoop` | load_stalls.rs (verify) | yes | ffx-sound/src/ffxfmod.rs:247 |
| `0x00707dc0` | `FmodCmd_voiceRead` | fmod_trace.rs (opt) | yes | ffx-system/src/m5b_sync.rs:255 (handler table 0x00c3a368[0x10]) |
| `0x0070b5c0` | `FmodVoice_start` | fmod_trace.rs (opt) | yes | ffx-sound/src/ffxfmod.rs:174,664 |
| `0x0071a4e0` | `updateVFXRenderDataShapeField` | vfx_cull.rs | yes | ffx-field/src/ke.rs:186; live 0/572/4421 |
| `0x0071c0b0` | `updateVFXRenderDataShp_OShapeVu1` | vfx_cull.rs | yes | ffx-glue-other/src/m5v_c.rs:53 |
| `0x0071edb0` | `JobSchedule_pppPart_fillBuffer_Kick` | hidden.rs | yes | ffx-sg/src/m5main_loop.rs:857; live 59/60/225 |
| `0x00727110` | `JobSchedule_pppPart_fillBuffer_drawShp` | vfx_cull.rs | yes | ffx-glue-other/src/h4_d1.rs:23; live 54/467/820 |
| `0x00728f10` | `pppCheckViewCylinder` | vfx_cull.rs | yes | ffx-vfx/src/fp.rs:1372; live 35/468/1392 |
| `0x0076c320` | `CDfileSize_CD` | file_mods.rs (removed B255) | **no** | Absent from `ffx_host::ports::table()`; PC uses `CDfileSize_PC` (ffx-host/src/mods.rs:420) |
| `0x0076c490` | `CdReadSync` | load_stalls.rs (trace) | yes | ffx-system/src/m5b_hdd.rs:162, ffx-chara/src/sys.rs:100 |
| `0x0076e660` | `MovieCdReadTaskLoop` | load_stalls.rs (trace) | yes | ffx-system/src/cd.rs:308 |
| `0x00798b70` | `MsBtlGetTerm` | ap_share.rs | yes | ffx-battle/src/process.rs:789 |
| `0x00798fd0` | `MsFieldItemGet` | abi/pickups.rs | yes | ffx-script/src/vm/bridge/native_move.rs:3864 |
| `0x007ab910` | `MsAddEquipment` | abi/pickups.rs | yes | ffx-menu/src/tk.rs:7378 |
| `0x007fb740` | `op_et_bindeff2_walk` | fxevents.rs | yes | ffx-chara/src/attach.rs:321 |
| `0x007fc2e0` | `op_et_eff` | fxevents.rs | yes | ffx-battle/src/death.rs:36; live 0/0/11 |
| `0x007fc780` | `op_et_monster_init` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:908 |
| `0x0080b520` | `opus_osu_set` | fxevents.rs | yes | ffx-vfx/src/et.rs:1492 |
| `0x0081fd30` | `Sg_CanSpeedUp` | host_cost.rs (opt) | yes | ffx-sg/src/state.rs:3482 |
| `0x0081ff80` | `HandleSaveDataScreen` | abi/saves/screen.rs | yes | ffx-sg/src/m5main_loop.rs:122; live 67/68/233 |
| `0x00820ae0` | `Sg_MainLoop` | media.rs (wrap) | yes | ffx-sg/src/m5main_loop.rs:856; live 67/68/233 |
| `0x00822840` | `updateFFX` | host_cost.rs (opt) | yes | ffx-sg/src/m5main_loop.rs:893 |
| `0x00825650` | `Ch_Allocate2` | load_stalls.rs (trace) | yes | ffx-menu/src/tk.rs:28994 |
| `0x00825a40` | `Ch_BlkGetHandle` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:888 |
| `0x00826340` | `Ch_ClothMeshMapping` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:1830 |
| `0x008277f0` | `SG_InitBones` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:906 |
| `0x00827d10` | `Ch_OnCharacterInstanceLoaded` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:914 |
| `0x00827e90` | `Ch_PreCalcActiveClothMesh` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:1840 |
| `0x00828c10` | `InsideTriangle` | cloth_bind.rs (fast) | yes | ffx-chara/src/cloth.rs:933; live 416/4430/416 |
| `0x0082a5e0` | `Ch_ReadSync` | load_stalls.rs (trace) | **partly** | Table: motion.rs:1586; skipped by direct call in handle.rs:1393,1401 (fixed via `t_cd_sync`) |
| `0x00832760` | `Ch_CalcElement` | calc_element.rs, load_stalls.rs(trace) | yes | ffx-chara/src/handle.rs:895; live 415/332/1634 |
| `0x00834e60` | `Ch_NeckInit` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:898 |
| `0x00836870` | `ChN_ReadSystemMGRP` | load_stalls.rs (trace) | yes | ffx-battle/src/exchange.rs:54 |
| `0x008375f0` | `Chr_LoadMotionGroup` | load_stalls.rs (trace) | yes | ffx-script/src/vm/bridge/native_chr.rs:431 |
| `0x0083b670` | `Sg_EventjumpCacheChrs` | load_stalls.rs (trace) | yes | ffx-sg/src/state.rs:4320 |
| `0x0083c4d0` | `Sg_MemSetCheck` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:885 |
| `0x008405b0` | `Cache_Entry_ClothVertexBuff` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:1838 |
| `0x00840850` | `Cache_Exist_ClothVertexBuff` | load_stalls.rs (trace) | yes | ffx-chara/src/cloth.rs:931 |
| `0x00840890` | `Cache_Exist_RenderData` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:902 |
| `0x008408d0` | `Cache_Exist_ShadowMeshData` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:904 |
| `0x00840ac0` | `Cache_SetLock` | load_stalls.rs (trace) | yes | ffx-chara/src/handle.rs:900 |
| `0x00858b50` | `Native_MsgOpen` | abi/pickups.rs (moved B255) | **partly** | Table: native_move.rs:4904, msg.rs:355; skipped by `native_msg.rs:769,341` (fixed -> `0x008ade10`) |
| `0x008640f0` | `Msg_CloseWindow` | msg_skip.rs (trace) | yes | ffx-menu/src/tk.rs:12275 |
| `0x008641c0` | `AtelDecodeCommand` | atel_shadow.rs (opt; added B255) | yes | ffx-battle/src/atel.rs:56 |
| `0x008641e0` | `Script_Run` | atel_shadow.rs (opt) | **partly** | Table: helpers.rs:4626,6508,6510; skipped by helpers.rs:1066,1095 (fixed: chained `0x008641c0`, `0x008683e0`) |
| `0x008653f0` | `AtelDecodeSignal` | atel_shadow.rs (opt) | **partly** | Table: helpers.rs:4634,6598,6607, atel.rs:54; skipped by helpers.rs:1073,4011,7521 & signal.rs:613 (fixed: chained `0x008683e0`, `0x0086e8d0` in B255; `0x0086cb00`, `0x00869350` in B264) |
| `0x00867950` | `Atel_RunCtrlWorkers` | msg_skip.rs | yes | ffx-script/src/vm/bridge/helpers.rs:9238; live 171/165/669 |
| `0x008683e0` | `Atel_CtrlStart` | atel_shadow.rs (opt; added B255) | yes | ffx-script/src/vm/bridge/helpers.rs:805 (ctrl `+0x50` callback) |
| `0x00869350` | `AtelExecReturn2` | atel_shadow.rs (opt; added B264) | yes | ffx-battle/src/atel.rs:250, damage_end.rs:108 |
| `0x0086c8b0` | `Atel_WindowsBusy` | msg_skip.rs | **partly** | Table: helpers.rs:6573, state.rs:1866; live 53/48/222; skipped by helpers.rs:4615 (event init only) |
| `0x0086cb00` | `AtelInitBasicWork` | atel_shadow.rs (opt; added B264) | yes | ffx-script/src/vm/bridge/helpers.rs:8355,8746,8759,9742 |
| `0x0086e8d0` | `Atel_RequestBattleEndEntries` | atel_shadow.rs (opt; added B255) | yes | ffx-script/src/vm/bridge/helpers.rs:6408 |
| `0x008864b0` | `SndGetStreamState` | msg_skip.rs | yes | ffx-battle/src/m5_battle.rs:1746, native_btl2.rs:869; live 0/0/151 |
| `0x008866b0` | `SndKickFoot` | fxevents.rs | yes | ffx-chara/src/attach.rs:351 |
| `0x0088e070` | `TkInitScene` | abi/saves.rs, abi/saves/load.rs | yes | ffx-menu/src/start.rs:77; live 3/3/3 |
| `0x0088e800` | `TkBackupEventJump` | abi/saves.rs | yes | ffx-menu/src/start.rs:622 |
| `0x008ab910` | `TOControlMessageWindow` | msg_skip.rs | yes | ffx-sg/src/m5main_loop.rs:155; live 65/66/231 |
| `0x008ade10` | `TOOpenWindowAndMessage` | msg_skip.rs, abi/pickups.rs | yes | ffx-script/src/vm/bridge/native_msg.rs:149 |
| `0x008b64a0` | `TOFuncPadMessageNormal` | msg_skip.rs (trace) | yes | ffx-system/src/tolib.rs:1145 |
| `0x008b6b70` | `TOGetControlPadStatus` | msg_skip.rs | **partly** | Table: tolib.rs:4407 (field); skipped by window.rs:1292 (menu-only, msg_skip ineligible) |
| `0x008b7ca0` | `TOGetMessageStatus` | msg_skip.rs | **partly** | Table: native.rs:92, native_btl2.rs:834,865; live 0/0/151; skipped by window.rs:267 (fixed: chained `0x008b8530`) |
| `0x008b8530` | `TOIsMessageStatus3Pressed` | msg_skip.rs (added B255) | yes | ffx-script/src/vm/bridge/native_btl2.rs:835,869 |
| `0x008bda60` | `TkBtlEndGetText` | abi/pickups.rs | yes | ffx-menu/src/tk.rs:1918 |
| `0x008de370` | `TkMenuMessageLayout` | msg_skip.rs (trace) | yes | Method tables 0x00c5b200/0x00c5b224 (ffx-menu/src/tk.rs:7152,9406) |
| `0x008de5d0` | `TkMenuMessageLayout2` | msg_skip.rs (trace) | yes | Method tables 0x00c5b200/0x00c5b224 (ffx-menu/src/tk.rs:9406) |
| `0x009f3c30` | `renderWorldCulledSorted` | world_skip.rs | yes | ffx-prender/src/world.rs:47; live 580/534/1940 |
| `0x00a27170` | `PVideoPlaybackWin32_AudioRead` | movie_eof.rs, fmod_trace.rs(opt) | yes | ffx-pcui/src/l9_video.rs:22 |
| `0x00a273b0` | `PVideoPlaybackWin32_AudioInit` | movie_eof.rs | yes | ffx-pcui/src/l9_video.rs:530 |
| `0x00a278f0` | `PVideoPlaybackWin32_AudioShutdown` | movie_eof.rs, fmod_trace.rs(opt) | yes | ffx-glue-other/src/h4_i1.rs:35 |
| `0x00a27ee0` | `PVideoPlaybackWin32_FmodReadCallback` | media.rs (wrap) | yes | ffx-pcui/src/l8_pcui.rs:383 |
| `0x00a27f20` | `PVideoPlaybackWin32_open` | media.rs (wrap) | yes | ffx-glue-other/src/h4_i2.rs:20 |
| `0x00a28430` | `PVideoPlaybackWin32_terminate` | media.rs (wrap) | yes | ffx-glue-other/src/movie.rs:15 |
| `0x00a288f0` | `IggyMenu_ctor` | flash.rs (wrap) | yes | ffx-glue-other/src/h4_i3.rs:204; live 4/4/4 |
| `0x00a28ba0` | `IggyMenu_callIggyAS3External` | flash.rs (wrap) | yes | ffx-glue-other/src/h4_c4.rs:135; live 74/74/74 |
| `0x00a3dd90` | `CDataFrameQueue_Front` | movie_eof.rs, fmod_trace.rs(opt) | yes | ffx-pcui/src/l9_video.rs:45 |
| `0x00a428a0` | `CDfileSize_PC` | file_mods.rs (+ffx_host::mods) | yes | ffx-system/src/cd.rs:414, m5main3_cd.rs:52; live 157/181/191 |
| *(Rust callback)* | `debug_hook::{event,ctrl_remove}` | atel_breaks.rs | yes | Carried patch `ffx-script-debug-hooks.patch` inside `run::script_run` |
